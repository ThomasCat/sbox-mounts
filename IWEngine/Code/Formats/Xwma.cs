using System.Buffers.Binary;

namespace IWEngine.Formats;

/// <summary>
/// Decodes xWMA: Windows Media Audio 2 in a RIFF file, which is how World at War keeps the sounds it did not mean to pack
/// itself. The sound is cut into frames of up to 2048 samples, and those into blocks, of which each is a curve of volumes
/// over its frequencies and the frequencies themselves, both as prefix codes; what they left out is made up for with noise.
/// </summary>
sealed class Xwma
{
	const int MinBlockBits = 7, NoiseSize = 8192, HighGains = 7, Scales = 6;

	/// <summary>The sound as samples of 16 bits, or null if this is no xWMA.</summary>
	public static byte[] Decode( ReadOnlySpan<byte> file, out int rate, out int channels )
	{
		rate = channels = 0;
		if ( !IsXwma( file ) ) return null;
		ReadOnlySpan<byte> format = default, data = default;
		long whole = 0;
		for ( int at = 12; at + 8 <= file.Length; )
		{
			uint id = BinaryPrimitives.ReadUInt32LittleEndian( file[at..] );
			int size = (int)Math.Min( BinaryPrimitives.ReadUInt32LittleEndian( file[(at + 4)..] ), (uint)(file.Length - at - 8) );
			var chunk = file.Slice( at + 8, size );
			if ( id == 0x20746d66 ) format = chunk;
			else if ( id == 0x61746164 ) data = chunk;
			// how many bytes each packet has brought it to
			else if ( id == 0x73647064 && size >= 4 ) whole = BinaryPrimitives.ReadUInt32LittleEndian( chunk[(size / 4 * 4 - 4)..] );
			at += 8 + size + (size & 1);
		}
		if ( format.Length < 16 || data.IsEmpty || BinaryPrimitives.ReadUInt16LittleEndian( format ) != 0x161 ) return null;
		channels = BinaryPrimitives.ReadUInt16LittleEndian( format[2..] );
		rate = BinaryPrimitives.ReadInt32LittleEndian( format[4..] );
		int bytes = BinaryPrimitives.ReadInt32LittleEndian( format[8..] ), packet = BinaryPrimitives.ReadUInt16LittleEndian( format[12..] );
		if ( channels is < 1 or > 2 || rate is < 8000 or > 48000 || bytes <= 0 || packet < 8 ) return null;

		var decoder = new Xwma( rate, channels, BitRate( rate, channels, bytes * 8 ) );
		for ( int at = 0; at + packet <= data.Length; at += packet ) decoder.Packet( data.Slice( at, packet ) );
		// the last frame's second half, which nothing comes to overlap; and the encoder begins two frames early
		for ( int i = 0; i < decoder._frameLength; i++ )
			for ( int c = 0; c < channels; c++ ) decoder.Add( decoder._out[c][i] );
		var samples = decoder._samples;
		samples.RemoveRange( 0, Math.Min( samples.Count, decoder._frameLength * 2 * channels ) );
		int count = samples.Count;
		if ( whole > 0 && whole / 2 < count ) count = (int)(whole / 2);
		count -= count % channels;
		var result = new byte[count * 2];
		for ( int i = 0; i < count; i++ ) BinaryPrimitives.WriteInt16LittleEndian( result.AsSpan( i * 2 ), samples[i] );
		return result;
	}

	/// <summary>
	/// How closely a sound is really packed, which is what its codes go by. The encoder has only so many ways for each kind
	/// of sound, and for one it was asked to pack less than it can it writes what it was asked for, not what it did.
	/// </summary>
	static int BitRate( int rate, int channels, int said )
	{
		int most = (channels, rate) switch { (1, 22050 or 32000) => 20000, (1, 44100) => 48000, (2, 22050) => 32000, (2, 32000) => 48000, _ => int.MaxValue };
		return Math.Min( said, most );
	}

	public static bool IsXwma( ReadOnlySpan<byte> file ) => file.Length > 12 && BinaryPrimitives.ReadUInt32LittleEndian( file ) == 0x46464952 && BinaryPrimitives.ReadUInt32LittleEndian( file[8..] ) == 0x414d5758;

	// ---- the sound's shape -------------------------------------------------------------------

	readonly int _channels, _frameBits, _frameLength, _sizes, _offsetBits, _coefs;
	readonly bool _noisy;
	readonly int[][] _bands, _highBands;
	readonly int[] _highStart, _end;
	readonly float[][] _windows;
	readonly Mdct[] _mdct;
	readonly float[] _noise = new float[NoiseSize];

	// ---- where it is -------------------------------------------------------------------------

	readonly List<short> _samples = [];
	readonly float[][] _out, _exponents, _spectrum, _wave;
	readonly int[][] _levels, _highValues;
	readonly bool[][] _highCoded;
	readonly int[] _exponentSize, _coefCount;
	readonly float[] _maxExponent;
	readonly bool[] _coded;
	readonly float[] _power = new float[32];
	int _prevBits, _blockBits, _nextBits, _noiseAt;
	bool _reset = true;

	byte[] _bits = [];
	int _at, _limit;
	// the start of a frame that the next packet has the rest of
	byte[] _kept = [];
	int _keptSkip;

	Xwma( int rate, int channels, int bitRate )
	{
		_channels = channels;
		_frameBits = rate <= 16000 ? 9 : rate <= 22050 ? 10 : 11;
		_frameLength = 1 << _frameBits;
		// these are always written with blocks of any length, frames that run on into the next packet, and coded volumes
		int smaller = 3;
		if ( bitRate / channels >= 32000 ) smaller += 2;
		_sizes = Math.Min( smaller, _frameBits - MinBlockBits ) + 1;

		float high = rate * 0.5f, perSample = bitRate / (float)(channels * rate), both = channels == 2 ? perSample * 1.6f : perSample;
		_offsetBits = Log2( (int)(perSample * _frameLength / 8 + 0.5f) ) + 2;
		_noisy = true;
		if ( rate >= 44100 ) { if ( both >= 0.61f ) _noisy = false; else high *= 0.4f; }
		else if ( rate >= 22050 ) { if ( both >= 1.16f ) _noisy = false; else high *= both >= 0.72f ? 0.7f : 0.6f; }
		else if ( rate >= 16000 ) high *= perSample > 0.5f ? 0.5f : 0.3f;
		else if ( rate >= 11025 ) high *= 0.7f;
		else if ( perSample > 0.75f ) _noisy = false;
		else high *= perSample <= 0.625f ? 0.5f : 0.65f;
		_coefs = rate < 32000 ? 2 : both < 0.72f ? 0 : both < 1.16f ? 1 : 2;

		_bands = new int[_sizes][];
		_highBands = new int[_sizes][];
		_highStart = new int[_sizes];
		_end = new int[_sizes];
		_windows = new float[_sizes][];
		_mdct = new Mdct[_sizes];
		for ( int k = 0; k < _sizes; k++ )
		{
			int length = _frameLength >> k;
			_bands[k] = Bands( rate, length, _frameBits - MinBlockBits - k );
			_end[k] = (_frameLength - _frameLength * 9 / 100) >> k;
			_highStart[k] = (int)(length * 2 * high / rate + 0.5f);
			var highs = new List<int>();
			int pos = 0;
			foreach ( int band in _bands[k] )
			{
				int from = Math.Max( pos, _highStart[k] );
				pos += band;
				int to = Math.Min( pos, _end[k] );
				if ( to > from ) highs.Add( to - from );
			}
			_highBands[k] = [.. highs];
			_windows[k] = new float[length];
			for ( int i = 0; i < length; i++ ) _windows[k][i] = (float)Math.Sin( (i + 0.5) * Math.PI / (2 * length) );
			_mdct[k] = new Mdct( length );
		}

		uint seed = 1;
		float norm = 1f / 2147483648f * MathF.Sqrt( 3 ) * NoiseLevel;
		for ( int i = 0; i < NoiseSize; i++ )
		{
			seed = unchecked(seed * 314159 + 1);
			_noise[i] = unchecked((int)seed) * norm;
		}

		float[][] Each( int length ) => [.. Enumerable.Range( 0, channels ).Select( _ => new float[length] )];
		_out = Each( _frameLength * 2 );
		_exponents = Each( _frameLength );
		_spectrum = Each( _frameLength );
		_wave = Each( _frameLength * 2 );
		_levels = [.. Enumerable.Range( 0, channels ).Select( _ => new int[_frameLength] )];
		_highValues = [.. Enumerable.Range( 0, channels ).Select( _ => new int[32] )];
		_highCoded = [.. Enumerable.Range( 0, channels ).Select( _ => new bool[32] )];
		_exponentSize = new int[channels];
		_coefCount = new int[channels];
		_maxExponent = [.. Enumerable.Repeat( 1f, channels )];
		_coded = new bool[channels];
		_prevBits = _blockBits = _nextBits = _frameBits;
	}

	const float NoiseLevel = 0.02f;

	static int Log2( int value ) => value <= 0 ? 0 : System.Numerics.BitOperations.Log2( (uint)value );

	static readonly int[] Critical = [100, 200, 300, 400, 510, 630, 770, 920, 1080, 1270, 1480, 1720, 2000, 2320, 2700, 3150, 3700, 4400, 5300, 6400, 7700, 9500, 12000, 15500, 24500];

	/// <summary>The widths of the bands a block's volumes are given for: set down for the short blocks, and by ear for the rest.</summary>
	static int[] Bands( int rate, int length, int shortness )
	{
		if ( shortness < 3 && rate >= 22050 ) return (rate >= 44100 ? Bands44 : rate >= 32000 ? Bands32 : Bands22)[shortness];
		var bands = new List<int>();
		int last = 0;
		foreach ( int frequency in Critical )
		{
			int pos = Math.Min( (int)(((long)length * 2 * frequency + rate * 2) / (4L * rate)) << 2, length );
			if ( pos > last ) bands.Add( pos - last );
			if ( pos >= length ) break;
			last = pos;
		}
		return [.. bands];
	}

	static readonly int[][] Bands22 = [[4, 8, 4, 8, 8, 12, 20, 24, 24, 16], [4, 8, 8, 4, 12, 12, 16, 24, 16, 20, 24, 32, 40, 36], [4, 4, 4, 8, 4, 4, 8, 8, 8, 8, 8, 12, 12, 16, 16, 24, 24, 32, 44, 48, 60, 84, 72]];
	static readonly int[][] Bands32 = [[4, 4, 8, 4, 4, 12, 16, 24, 20, 28, 4], [4, 8, 4, 4, 8, 8, 16, 20, 12, 20, 20, 28, 40, 56, 8], [8, 4, 8, 8, 12, 16, 20, 24, 40, 32, 32, 44, 56, 80, 112, 16]];
	static readonly int[][] Bands44 = [[4, 4, 4, 4, 4, 8, 8, 8, 12, 16, 20, 36], [4, 8, 4, 8, 8, 4, 8, 8, 12, 12, 12, 24, 28, 40, 76], [4, 8, 8, 4, 12, 12, 8, 8, 24, 16, 20, 24, 32, 40, 60, 80, 152]];

	// ---- bits --------------------------------------------------------------------------------

	int Bit()
	{
		if ( _at >= _limit ) { _at++; return 0; }
		int bit = _bits[_at >> 3] >> (7 - (_at & 7)) & 1;
		_at++;
		return bit;
	}

	int Bits( int count )
	{
		int value = 0;
		while ( count-- > 0 ) value = value << 1 | Bit();
		return value;
	}

	int Symbol( Codes codes )
	{
		int at = 0;
		while ( true )
		{
			at = codes.Tree[at * 2 + Bit()];
			if ( at < 0 ) return ~at;
			if ( at == 0 ) return -1;
		}
	}

	void Read( byte[] bits, int from, int limit ) => (_bits, _at, _limit) = (bits, from, Math.Min( limit, bits.Length * 8 ));

	// ---- packets, frames and blocks ----------------------------------------------------------

	void Packet( ReadOnlySpan<byte> packet )
	{
		var bytes = packet.ToArray();
		Read( bytes, 4, bytes.Length * 8 );
		int frames = Bits( 4 ) - (_kept.Length == 0 ? 1 : 0);
		if ( frames < 0 ) { Lose(); return; }
		if ( frames == 0 )
		{
			// nothing but more of the frame begun before
			_kept = [.. _kept, .. bytes[1..]];
			return;
		}
		int rest = Bits( _offsetBits + 3 ), start = _at + rest;
		if ( start > bytes.Length * 8 ) { Lose(); return; }
		if ( _kept.Length > 0 )
		{
			var joined = new byte[_kept.Length + (rest + 7) / 8];
			_kept.CopyTo( joined, 0 );
			for ( int i = 0; i < rest; i++ ) joined[_kept.Length + (i >> 3)] |= (byte)(Bit() << (7 - (i & 7)));
			Read( joined, _keptSkip, _kept.Length * 8 + rest );
			if ( !Frame() ) { Lose(); return; }
			frames--;
		}
		Read( bytes, start, bytes.Length * 8 );
		_reset = true;
		for ( ; frames > 0; frames-- )
			if ( !Frame() ) { Lose(); return; }
		if ( _at > _limit ) { Lose(); return; }
		_keptSkip = _at & 7;
		_kept = bytes[(_at >> 3)..];
	}

	void Lose()
	{
		_kept = [];
		_keptSkip = 0;
		_reset = true;
	}

	bool Frame()
	{
		for ( int pos = 0; pos < _frameLength; pos += 1 << _blockBits )
			if ( !Block( pos ) ) return false;
		for ( int i = 0; i < _frameLength; i++ )
			for ( int c = 0; c < _channels; c++ ) Add( _out[c][i] );
		foreach ( var samples in _out ) Array.Copy( samples, _frameLength, samples, 0, _frameLength );
		return true;
	}

	void Add( float sample ) => _samples.Add( (short)Math.Clamp( MathF.Round( sample ), short.MinValue, short.MaxValue ) );

	bool Block( int pos )
	{
		int wide = Log2( _sizes - 1 ) + 1;
		if ( _reset )
		{
			_reset = false;
			_prevBits = _frameBits - Bits( wide );
			_blockBits = _frameBits - Bits( wide );
		}
		else (_prevBits, _blockBits) = (_blockBits, _nextBits);
		_nextBits = _frameBits - Bits( wide );
		int smallest = _frameBits - _sizes + 1;
		if ( _prevBits < smallest || _blockBits < smallest || _nextBits < smallest ) return false;
		int size = _frameBits - _blockBits, length = 1 << _blockBits;
		if ( pos + length > _frameLength ) return false;

		bool together = _channels == 2 && Bit() != 0, any = false;
		for ( int c = 0; c < _channels; c++ ) any |= _coded[c] = Bit() != 0;
		if ( any )
		{
			if ( !Spectrum( size, length, together ) ) return false;
			if ( together && _coded[1] )
			{
				if ( !_coded[0] ) Array.Clear( _spectrum[0] );
				_coded[0] = true;
				for ( int i = 0; i < length; i++ ) (_spectrum[0][i], _spectrum[1][i]) = (_spectrum[0][i] + _spectrum[1][i], _spectrum[0][i] - _spectrum[1][i]);
			}
		}
		for ( int c = 0; c < _channels; c++ )
		{
			if ( _coded[c] ) _mdct[size].Inverse( _spectrum[c], _wave[c] );
			else if ( together && c == 1 ) Array.Copy( _wave[0], _wave[1], length * 2 );
			else Array.Clear( _wave[c], 0, length * 2 );
			Overlap( _wave[c], _out[c], _frameLength / 2 + pos - length / 2, length );
		}
		return true;
	}

	/// <summary>Lays a block over the end of the one before, each side as steep as the shorter of the two that meet there.</summary>
	void Overlap( float[] wave, float[] samples, int at, int length )
	{
		int side = 1 << Math.Min( _blockBits, _prevBits ), flat = (length - side) / 2;
		var window = _windows[_frameBits - Math.Min( _blockBits, _prevBits )];
		for ( int i = 0; i < side; i++ ) samples[at + flat + i] += wave[flat + i] * window[i];
		for ( int i = flat + side; i < length; i++ ) samples[at + i] = wave[i];

		side = 1 << Math.Min( _blockBits, _nextBits );
		flat = (length - side) / 2;
		window = _windows[_frameBits - Math.Min( _blockBits, _nextBits )];
		for ( int i = 0; i < flat; i++ ) samples[at + length + i] = wave[length + i];
		for ( int i = 0; i < side; i++ ) samples[at + length + flat + i] = wave[length + flat + i] * window[side - 1 - i];
		for ( int i = flat + side; i < length; i++ ) samples[at + length + i] = 0;
	}

	bool Spectrum( int size, int length, bool together )
	{
		int gain = 1, more;
		do gain += more = Bits( 7 ); while ( more == 127 && _at < _limit );
		int levelBits = gain < 15 ? 13 : gain < 32 ? 12 : gain < 40 ? 11 : gain < 45 ? 10 : 9;

		var highs = _highBands[size];
		for ( int c = 0; c < _channels; c++ ) _coefCount[c] = _end[size];
		if ( _noisy )
		{
			for ( int c = 0; c < _channels; c++ )
			{
				if ( !_coded[c] ) continue;
				for ( int i = 0; i < highs.Length; i++ )
					if ( _highCoded[c][i] = Bit() != 0 ) _coefCount[c] -= highs[i];
			}
			for ( int c = 0; c < _channels; c++ )
			{
				if ( !_coded[c] ) continue;
				int? value = null;
				for ( int i = 0; i < highs.Length; i++ )
				{
					if ( !_highCoded[c][i] ) continue;
					if ( value is { } before )
					{
						int step = Symbol( Tables[HighGains] );
						if ( step < 0 ) return false;
						value = before + step - 18;
					}
					else value = Bits( 7 ) - 19;
					_highValues[c][i] = value.Value;
				}
			}
		}

		if ( _blockBits == _frameBits || Bit() != 0 )
		{
			for ( int c = 0; c < _channels; c++ )
			{
				if ( !_coded[c] ) continue;
				if ( !Exponents( c, size, length ) ) return false;
				_exponentSize[c] = size;
			}
		}

		for ( int c = 0; c < _channels; c++ )
		{
			if ( !_coded[c] ) continue;
			var levels = _levels[c];
			Array.Clear( levels );
			var codes = Tables[_coefs * 2 + (c == 1 && together ? 1 : 0)];
			for ( int at = 0; at < _coefCount[c]; at++ )
			{
				int code = Symbol( codes );
				if ( code < 0 ) return false;
				if ( code == 1 ) break;
				int level;
				if ( code == 0 )
				{
					level = Bits( levelBits );
					at += Bits( _frameBits );
				}
				else
				{
					level = codes.Level[code];
					at += codes.Run[code];
				}
				if ( Bit() == 0 ) level = -level;
				levels[at & (length - 1)] = level;
			}
		}

		float scale = 1f / (length / 2);
		for ( int c = 0; c < _channels; c++ )
			if ( _coded[c] ) Shape( c, size, length, MathF.Pow( 10, gain * 0.05f ) / _maxExponent[c] * scale, scale );
		return true;
	}

	bool Exponents( int channel, int size, int length )
	{
		var exponents = _exponents[channel];
		int value = 36, at = 0;
		float most = 0;
		foreach ( int band in _bands[size] )
		{
			int step = Symbol( Tables[Scales] );
			if ( step < 0 ) return false;
			value += step - 60;
			float volume = MathF.Pow( 10, value / 16f );
			most = MathF.Max( most, volume );
			for ( int i = 0; i < band && at < length; i++ ) exponents[at++] = volume;
		}
		_maxExponent[channel] = most;
		return most > 0;
	}

	/// <summary>Gives what was read its volumes, and fills in with noise what was left out.</summary>
	void Shape( int channel, int size, int length, float gain, float scale )
	{
		var exponents = _exponents[channel];
		var levels = _levels[channel];
		var spectrum = _spectrum[channel];
		int from = _exponentSize[channel];
		float Volume( int i ) => exponents[(i << size >> from) & (_frameLength - 1)];
		if ( !_noisy )
		{
			int count = _end[size];
			for ( int i = 0; i < count; i++ ) spectrum[i] = levels[i] * Volume( i ) * gain;
			Array.Clear( spectrum, count, length - count );
			return;
		}

		var highs = _highBands[size];
		int at = _highStart[size], last = 0;
		for ( int j = 0; j < highs.Length; at += highs[j++] )
		{
			if ( !_highCoded[channel][j] ) continue;
			float sum = 0;
			for ( int i = 0; i < highs[j]; i++ ) sum += Volume( at + i ) * Volume( at + i );
			_power[j] = sum / highs[j];
			last = j;
		}
		at = 0;
		int read = 0;
		for ( int j = -1; j < highs.Length; j++ )
		{
			int count = j < 0 ? _highStart[size] : highs[j];
			if ( j >= 0 && _highCoded[channel][j] )
			{
				float loud = MathF.Sqrt( _power[j] / _power[last] ) * MathF.Pow( 10, _highValues[channel][j] * 0.05f ) / (_maxExponent[channel] * NoiseLevel) * scale;
				for ( int i = 0; i < count; i++, at++ ) spectrum[at] = Noise() * Volume( at ) * loud;
			}
			else
				for ( int i = 0; i < count; i++, at++ ) spectrum[at] = (levels[read++] + Noise()) * Volume( at ) * gain;
		}
		float tail = gain * Volume( Math.Max( at - 1, 0 ) );
		for ( ; at < length; at++ ) spectrum[at] = Noise() * tail;
	}

	float Noise()
	{
		float value = _noise[_noiseAt];
		_noiseAt = (_noiseAt + 1) & (NoiseSize - 1);
		return value;
	}

	// ---- frequencies to samples --------------------------------------------------------------

	/// <summary>The overlapping cosine transform, by way of a Fourier transform a quarter its length.</summary>
	sealed class Mdct
	{
		readonly int _length, _half;
		readonly float[] _re, _im, _cos, _sin, _turnCos, _turnSin, _line;
		readonly int[] _swap;

		public Mdct( int length )
		{
			(_length, _half) = (length, length / 2);
			(_re, _im, _cos, _sin, _turnCos, _turnSin, _line) = (new float[_half], new float[_half], new float[_half], new float[_half], new float[_half], new float[_half], new float[length]);
			_swap = new int[_half];
			int bits = Log2( _half );
			for ( int i = 0; i < _half; i++ )
			{
				double turn = -Math.PI * (8 * i + 1) / (8.0 * length), step = -2 * Math.PI * i / _half;
				(_turnCos[i], _turnSin[i]) = ((float)Math.Cos( turn ), (float)Math.Sin( turn ));
				(_cos[i], _sin[i]) = ((float)Math.Cos( step ), (float)Math.Sin( step ));
				for ( int b = 0; b < bits; b++ ) if ( (i >> b & 1) != 0 ) _swap[i] |= 1 << (bits - 1 - b);
			}
		}

		public void Inverse( float[] input, float[] output )
		{
			for ( int i = 0; i < _half; i++ )
			{
				float a = input[2 * i], b = input[_length - 1 - 2 * i];
				int to = _swap[i];
				_re[to] = a * _turnCos[i] - b * _turnSin[i];
				_im[to] = a * _turnSin[i] + b * _turnCos[i];
			}
			for ( int size = 2; size <= _half; size *= 2 )
			{
				int step = _half / size, half = size / 2;
				for ( int start = 0; start < _half; start += size )
				{
					for ( int k = 0; k < half; k++ )
					{
						int p = start + k, q = p + half;
						float c = _cos[k * step], s = _sin[k * step], re = _re[q] * c - _im[q] * s, im = _re[q] * s + _im[q] * c;
						(_re[q], _im[q]) = (_re[p] - re, _im[p] - im);
						_re[p] += re;
						_im[p] += im;
					}
				}
			}
			for ( int i = 0; i < _half; i++ )
			{
				_line[2 * i] = _re[i] * _turnCos[i] - _im[i] * _turnSin[i];
				_line[_length - 1 - 2 * i] = -(_re[i] * _turnSin[i] + _im[i] * _turnCos[i]);
			}
			for ( int i = 0; i < _half; i++ ) output[i] = -_line[i + _half];
			for ( int i = _half; i < _length + _half; i++ ) output[i] = _line[_length + _half - 1 - i];
			for ( int i = _length + _half; i < _length * 2; i++ ) output[i] = _line[i - _length - _half];
		}
	}

	// ---- codes -------------------------------------------------------------------------------

	/// <summary>A table of prefix codes as a tree: two ways on from each place, to another or, below nothing, what is meant.</summary>
	sealed class Codes
	{
		public readonly int[] Tree, Level, Run;

		public Codes( string lengths, string codes, string runs )
		{
			var length = Convert.FromBase64String( lengths );
			var code = Convert.FromBase64String( codes );
			var tree = new List<int> { 0, 0 };
			for ( int i = 0; i < length.Length; i++ )
			{
				int bits = code[i * 3] | code[i * 3 + 1] << 8 | code[i * 3 + 2] << 16, at = 0;
				for ( int b = length[i] - 1; b >= 0; b-- )
				{
					int way = at * 2 + (bits >> b & 1);
					if ( b == 0 ) tree[way] = ~i;
					else
					{
						if ( tree[way] == 0 ) { tree[way] = tree.Count / 2; tree.Add( 0 ); tree.Add( 0 ); }
						at = tree[way];
					}
				}
			}
			Tree = [.. tree];

			// the first two are a level written out and the end; the others are levels with so many silent frequencies before
			Level = new int[length.Length];
			Run = new int[length.Length];
			var run = Convert.FromBase64String( runs );
			for ( int i = 0, at = 2; i + 1 < run.Length; i += 2 )
				for ( int j = 0, count = run[i] | run[i + 1] << 8; j < count && at < Level.Length; j++, at++ ) (Level[at], Run[at]) = (i / 2 + 1, j);
		}
	}

	/// <summary>The format's own: three pairs for the frequencies, by how closely a sound is packed, then volumes and the gains of noise.</summary>
	static readonly Codes[] Tables =
	[
		new( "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" ),
		new( "CQUCBAQFBQUGBgYGBgcHBwcHBwcHBwcICAgICAgICAgICAgICAgICAkICAgICQkJCQkJCQkJCQkJCgoKCQkJCQoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsMDAwMDAwMDAwLCwsLCwwMDAwMDAwMDA0MDAwMDAwMDQwMDAwMDAwMDQwMDA0NDQ0MDAwMDAwNDA0NDQ0NDQ0ODg0NDQ0NDQ0MDAwNDQ0NDQ0NDQ0NDQ0NDQ4NDg0NDQ0NDg0ODg0ODg0ODQ0ODg0ODg4ODg4ODg4PDg4ODg8PDw4ODQ0MDA0NDQ4ODw4PDw4NDg8PDw4ODg4PDg4PDw8ODw4ODg4ODw8QDw8PDg8PDw8ODhAODw4ODw8PDxAPDg8PDxAPDw4ODgQHCAgJCQkJCgoLCwsLCwsMCwsLDAwMDAwMDAwMCwwMDA0NDQ0NDQ0MDA0NDQ0ODg0ODQ0NDg4PDw4NDQ0ODg8PDxAODxERDw8PDw8OEA4QEBAQEBAPDxEPEA8GCAoKCgsLCwwMDQ0NDQ4NDg0ODg4ODg8PDg4ODg4ODw8PDxAPDxAPDw8OEA8PEhEQEQ8ODxAQExETEBEPBwoLDAwMDA0NDQ4PDg8PEA8ODg8QDxAQEBAPDwcLDA0NDg4PDw8ICw0ODg8JDA4ODwkNCg0KDgoOCw8LDwsODA8MDQ0NDQ0NDg0ODg4ODg4PDg8QDw4PEA8P",
			"FQEAAgAAAQAAAAAADQAABwAAEwAAHQAACAAADAAAIwAAKwAAPwAAFwAAGwAAQwAASQAAUAAAVQAAVAAAZwAAZAAAewAALQAAKAAAKgAAhQAAiQAAKwAANQAAkAAAkQAAlAAAiAAAwQAAxgAA8gAA4wAAxQAA4gAANgAA8AAApwAAzQAA+wAAWQAAFgEAAwEACAEAKwEALQEAiAEALgEATAEAwwEAhwEA5wEAbwAAlAAAaQAA5gEAygEARwEAlQEApwAAEwIACQIAAwMAlQIAiQIAjAIAjQIAEgMAMAMAmwIACAMAKAMAmgIAXgIAxQMAhAMAnwMAlwMAlgIALgMAMgMAxgMA5gMALQEA0QAAAgQA3QAAYQEAKwEAJwEAXQQAAQYAqwQAXwQAEAQAvwQAKAUAXAQAJAQAAAQAEQUAGAYAPQcAOgYAFAYAPAcAwAcAzwcAAggAZgkAZAkAUQkAoAgARgMAAwgAUgoASgIAwQcAPwYAJgEABgQAiQcAoggAYAkAZwkABQwAcAwAeQwAXQoAJgwATQwAcgMApQgACAwAxQIAEQ8AxAwAjg8AFg4AlgQAdw4AnA8AJQwAHg8AJwwAHw8AFw4AzQwAVQMACQwAeAwAkA8AIQUAVwMAVgMAjgYAnQ8ABAwAWA4AIAoALAoATAwALwUAjQ8AeBEAUxAAlxAADxgADRgA+xIAqhIAKiAAQAoA7RgA6xwAVRQA4xgAoRIAVAMAUwMAHA8AewwANwwAHRAAyxIAQhEAfRkAlRAAOx4AaxgAiAUAKhwAuBQAOh4A7BgARh8A+hIAUwoA6BwAVQoAKRwAexEAUhAAoBIAiQUAUAkAKxwAUAoAiyAADhgAJyAAViUAIB4A5wYAKBwAehkAhAYAoiAAIh8AGDAAzzkAJT4AVyUATCkApigAEQ0AqSgAeSkARg0AVgoAzjkAzDAAmjIAnRQAD1EAHEUAKCAAmTIA7RwAuRQAhQ8AegwAABgAQQMAyhIAyDkAnTIADQ0AID4ARFEARQ0A0DAAbRgA1TAADw0AQA0AFEEAoSAAfykAJD4A8TIAR0AA1DAAqCgADg0AHUUAREAAfikAQkAA0jAAzzAAIT4AJj4ApSgAGkUASA0AFhoARA0AGEUAmxQAyjkAmBQAPUAAG0UAnBQA8zIAyzAAc4AAIj4AmlIAqiAAzDkAinMAMGUAiXMAk2EAcYAAQ0AAzjAAR1EAiHMARVEAcoAAIUUARw0AfCkAzTAAyjAACwAADAAAgwAA5AAASAAAAgEAzAEA9QEAlwAACwIAJAEAUwQAJwYAOQYABQYAFwUAuAEAYwYAZwYAwwcAIwgAYQkAYwkAWg4AWQ4AKwoAvwwAkgIALQoA0AcAUwkAxQwAhA8AqwQApxQAigYAehEALgUAQhQALAUAdwwAjw8AqgQAlBAAARgAxBIAeykAUgkAGR8ApQYASREAxRIAAxgA8iIAmzIAIEUAnhQAEw0AFh8A6RwAHBAA5gYAyTkAkWEAjnwAkmEAY8oAzTkAkGEAhGgAhWgAgnMASQ0AQQ0ADEUAmhQA0TAAd4AAIz4AFRoAAecAAucAeYAAKoIAGKIAh3gAP0AAC1IAm1IAAOcAGUUABwAA4AAA0AAAmwMA5QMAYwEAPgYAyQcABggAVAkARBAARB8AfBkARR8AUQoARx8AUQkALQUAkSIALwkAVAoAEg0AfSkADA0AmRQAnjIA8DIAJSAAxjkAVwoARj4AQg0Ai3MARlEARkAAeIAADlEAhngABCkAVkEAV0EAMmAA0zAAzosAQEAAPkAAFKQAVwQBdYAAh2gAj3wAxzkAh3MAcIAAz4sAKkgBVgQBK0gBFxoAhmgADUUAEwAAawAAFQYACwgAKwgAUgkAWw4A4hgAbBgAGB8AnzIAQw0AKT4AQFEAQVEAYsoAM2AAQjwAKD4AD0UAGqIAhHMAGaIAA+cAG6IAFBoAg3MA5kUAegAALAEAzAwAjwYAAhgAUgoAUwkARUAAIBoAH0UApAAANQcA7BwAKSAAoyAAHkUAaQAAJAwAJCAA8jIAQlEAlgEAIwUApgAAexkACwMALgkA6QMAJz4AYAEAQ1EAUgYAQUAANAcApygADwgAgxQAfAkAQAMAiwYAIgUAVBAAlhAAFx8AKyAA6hwAoCAAeCkAJiAAeikAyzkAKz4AnxQAnDIAhXMAdIAADkUAKj4ASVEAdoAAhnMASFEA",
			"NwFbAD0AHAAKAAYABQACAAIAAgACAAIAAgACAAIAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQA=" ),
		new( "CwkCAwQEBQYGBwcICAgJCQkJCgoKCgsLCwsLCwsMDAwMDAwMDAwNDQ0NDQ0NDQ0ODg4ODg4ODg4ODg4ODg8PDw8PDw8PDw8PDw8PDw8QDxAQEBAQEBAQEBAQEBAQEBAQERERERERERERERESERERERERERISERESERESERISEhITEhISEhISFBISEhMTEhMSExMSExMSExMTExITExMTExMTFBQUExMUExQTExQTExQUFBQTFBUTAwUHCAkJCgsLDAwMDQ0NDQ4ODg4PDw8PDw8PDw8PDxAQDw8PDxAQEBAREBEREBERERERERAREREREhEREhISEhITEhISEhISExMSEhISExITExMUExITExMTExMTExMTFBQTFBMUExQTExUUFBMEBwgKCwsMDA0NDg4ODg8PDw8PEBAQEBAQEBEREREREREQEBAQERERERISEhEREhISEhISEhISExISEhMSExMTFBQUExMTExMTExUVFBMFCAoLDA0NDQ4ODw8PDxAQEBAQERERERERERESERIRERERERERERERERMSExISEhISExIRERISExMTExISEhMGCQsMDQ0ODg4PDxAQEBAQEBERERISEhISEhISEhISERISERISEhISEhMTEhISExMTFBMTEhMTFBUVExMSBgoMDQ4ODg8PDxAQERERERERERISExISEhMSEhITEhISEhISEhISEhITFBQTExMTFBQTFBMTExQUFBMTEhMHCgwNDg8PDxAQEREREREREhISEhMSExMTFBMSExMSEhMTExITExQTEhQVFBQTExUUFRQUFBMTFBQVFBMHCw0ODw8PEBAREREREhISEhITFBMTFBMTExMTExMTEhITFBMTExQTExMUExQUFRQUFBUWFBMUFBUUFRQTCAsNDg8QEBARERESEhISEhMSExMTExUTExUTFBQUExISCAwODxAQEBARERETEhITExQTEhQTFBQTExQUFRUUExMTExMTFBUUExMIDA4PEBARERESEhITExMTExMUFRQVExUUFBQUFRQTFBMUFBQTFhUVEwkMDg8QEREREhISExMTExQTExMJDQ8QERESEhITEhQTFBQUEwkNDxARERISEhQSExQUFBQTFBMJDQ8QERISEhMTExMKDhAREhITExMTEwoOEBESEhITEwoOEBESEhITExQTCg4QEhISExQTEwoOERISEgoPERITExUTCw8REhITEwsPERITEwsPERILDxITEwsPEhMTCxASEwsPEhMLEBIMEBITDBATDBATExMMEBMMEBMTDBASDBATDBETDBETDBETDBETDRENEQ0RExMNEQ0REw0RDRITDRETDRINEQ0SDRINEg0SDRINEg4SEw4SDhIOEg4SDhMOEw4SDhIOEg4TDg4SDg4TDhIOEw4TDg8TDw8PDxMPEw8PEw8PEw8TDxMPEw8PDw8PDw8PDw8PEA8PDxAQEA8QEBAQEBAQEBAQEBAQEBAQEBAQEBEQEBARERARERARERERERERERERERERERERERESERERERERERESERESERERERISERERERERERIREhIRERESEhIREhESEhISEhISEhIREhISEhMSEhISEhISEhISEhISEhISEhITEhITEhISExITEhITEhITExMTExITEhMSExMSEhMTExMTExMTExMSExMTExMSExMTExMTExMTExQTExMTFRMTFBMUExMTExMUFBQTExMUExMTFBQTFBMTFRQUExMTExMTFBMUFBQUFBQUExMVFBQTEw==",
			"5gMA9gAAAAAAAgAABgAADwAAGwAAKAAAOQAAPwAAawAAdgAAtwAA6AAA7wAAaQEApwEA1AEA3AEAxAIASQMAVQMAkQMA3AMAgQUAsgUAmAYADAcAVQcAOgcAdAcAzwcACgsAZgsALg0AXg0AGw4ArA4AWg4Afg8AoQ8APhYANxoAUhoAORwAsxoAXx0AthwAUh8A2R0ABCwALiwALSwAIywAZzQAozQAGzUAATUAXToAHDUAdTgA6j0AezkA2zkA8T0A2DkAtDsAClgATVgAQlgAE1sA6lgAfWkABmoAzGgAx2oAlmoA9HIAQ3UAtHIAIH0AA7AAtXMA5nsAgNEA0XsAuHwABn0AJX0A8tIAmtEANNMA3OEAKdUAhNUA0uEA4+UAxO4AZOUASfoAAWAB3O4A+vcALKMBMWEBA2AByPkAgO8BoNIBS6oBzvcA/qsBUKoBWKQBFqgB5MoB/tIBLtUBTKoBRcICodIBXaMBG8oB2NUBMfUBHMoBifMBr/QB56UD+1EDS8ICzksDTcICScICSsIC/C0H71cDAlAD5qUDMZQDO4QFd0oDMYQF86UD3aUD5eUDvVYDbpcD0qMGDVADxJQGvYAF6OUDlUsHbkoDfJcDMpQD0rAF2KMGuIAFy7AF17AF7i0H7S0H7C0HnEsHf5cD6i0HnksHfb4Hv4AF1bAFqMsHkUsH3eUDcWELs0YNuUYNocsHn0sH4S0H9VkO6+UDBAAAFQAAOAAAdQAA6AAA0wEARwMAnAMAkAYASgcAYAsAkw4AdA8APRYAWhoAJB0AvhwASx8AaDQAYjUARzkAgj4ABFgAElsAA1gAbWkAnmoAfGkAeGkA+2oAsnQA9XIAwHMAQXUARGkAt3QA03AAqXsAsbAAr9EA3eEA4uUAo+EAw+4AL2EBYekA2u4AjucASPoALGEBEeUAZeUAU+kASqoBneUALNUBEagB58oB/KsBLdUBz8oBBc8BVMICckoDrPQBa5cDcUoD2cYCc9gCakoD51cDTEYD9eUDM4QFOvUBClAD6lcDc0oDL5QD5VcDdZcDzZQGcpcDpcsH76MGg1QDmEsHwbAFcJcD16UDM5QDNJQDzpQGvoAF/+UD7KMGb2ELsUYN0aMG5S0HbksH6S0HAOcDtkYN6aMGaUsHdVYOuEYNqssH0aUDDAAAPAAA6wAA8QEApAMAqAYA1QcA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T0YDb0oDge8BS0YDlp0Dg/MBN/UBFM8BzsUCDlADUcIC7MoBh/MBVEYD5FcDeNgCC1ADgFQD6KUDjlQDZEsDqPQBA1AD3+UDcNgC5lcD8OUDWu8B6qUDiPMBA+cDTsIC4qUD/VED3cYCBOcD/lEDddgCx7AFapcD5qUDI5QDgIQFRsIC46UDd9gC8eUDvqsDiYQF+eUD4FcDvKsDxrAFZ5EGZZEG6eUDIpQDb5cDfZcD3uUDyaMGmIsF9qUD0KUDhoQFwaMG/OUD3LAFj1QDLZQDyZQGhIQF6KUDm0sHlksH0JQGiIQF5KUDKpQDwi4HdpcD0bAFz7AF1qUD/FkOyLAF5+UDt8sHhw4Hq8sHwrAFw5QGjkoH8+UDzaMG/i0HLjsHwC4HxZQGN4QFyJQG/y0HNZQDPYQF16MGwS4HyCINz5QGc2EL/uUDu4AF8lkObmELdWEL2qUDvbAFzJQGPIQFx5QGkksHwy4HxpQGcGELrMsHMxcLpMsHZ2EL5y0H5C0HwKMG7+UDZS4W4y0H+y0HX6MG66MG",
			"tQBuAE4APwA9AD4APAA9ACEAKQApABMAEQATAAwACwAJAAsACgAGAAgABwAGAAQABQAFAAQABAADAAQAAwAFAAMABAADAAMAAwADAAMAAwACAAIABAACAAMAAgADAAMAAgACAAIAAgACAAIAAgACAAMAAgACAAIAAgACAAIAAgACAAIAAgABAAIAAQACAAIAAgACAAEAAgABAAEAAQACAAIAAQACAAEAAgACAAIAAgABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQA=" ),
		new( "CQcCAwQEBQUGBgYGBwcHBwcICAgICAgICQkJCQkJCQkJCgoKCgoKCgoKCgsLCwsLCwsLCwsLCwsLDAsMDAwMDAwMDAwMDAwMDAwMDAwNDQ0NDQ0NDQ0NDQ0NDQ0NDQ0NDQ4NDg4NDg0NDg4ODg4ODg4ODg4ODg4ODg4ODg4ODg8ODg8ODg8PDw8PDw8PDw4PDw8PDw8PDw8PDg8PDw8PDw8PDxAPEBAQEA8PEBAQEBAPEBAQDxAPDxAPEBAQEBAQEBAQEBAQEBAQERAREBEREBEQERAQEREREBEQEBEQERARERAQEREREREREREQEREQEREREREREREQEhERERERERERERERERAREREREREREREREREREREREhERERESERESExERERIRERESEhIRERESEREREREREREREhISEhISEhISEhESEhISERISEhEREhISEhMSEhMTFBITEhMTEhMUEhMEBgcICQkJCgoKCwsLCwwMDAwMDA0NDQ0NDQ0NDg4ODg4ODg4ODg4ODg4PDw8PDw8PDw8QDw8PDxAQDxAQDxARERERERAQEBAQEREREBIRERESERESERERERESERISEhEREhMSEhEREhISEhMRERIUExMSExITExMTEQUHCQoKCwsMDAwNDQ0NDQ4ODg4ODw4PDw8PDxAQEBAQEBAQEBAQEA8QEBERERARERERERERERERERERERAQExISExETFBESEhISEhIGCAoLDAwMDQ0NDg4ODg8PDw8PDxAQEBAQEBERERAQERERERERERAQEBESEhIRExMSEhESExIREhITEhERBgkLDA0NDQ4ODg8PDw8PEBAQEBAQERAREREREREREhESERESEhMTEREHCgwNDQ4ODg4PEBAQEBAQEBAQEBERERESERISEhISEhISERESEhISEhIHCgwNDg8PDw8QEBERERERERERERESEREICw0ODw8PDxAQEhEREhEREhEREhITEhITExMSEhIICw0ODxAQEBARERESERITEhISEhISCAwODw8QEBARERISEhISEhISEQkMDg8QEBERERESCQwODxARERESCQ0PEBEREhESEQkNDxAREhISCg0PEBIKDhAREgoOEBEKDhASEgoOEBISCw8QCw8RCw8RCw8RCw8RCw8RDBARDA8MEAwQEgwQDBAMEAwQEQwQEgwRDRANEA0QEg0QDRENEQ0RDRENEQ0RDRENEQ0QDRENEQ0RDhEOEQ4RDg4OEQ4RDg4SDg4SDhIOEg4RDhEOEQ4OEg4PDw8ODw8ODw8PEg8SDw8RDw8PDw8PDw8PDw8QDw8PDxAQEBAQDw8PDxAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQERAQEBEQEBARERERERAREREREBAQERERERARERERERERERERERERERESEQ==",
			"sgEAaQAAAAAABAAABgAADgAAFAAAGQAAFgAAKwAAMAAAPQAAPAAAWgAAXwAAbQAAfgAAXwAAfwAAtgAAvAAA2AAA8gAA/gAAvAAA/AAAYQEAbgEAdAEAdgEAogEA4wEA8wEAdAEAegEA6gEAqAIAxAIA5gIAFAMARgMAZwMA6QMA5QIA7gIA1gMAVQUAVAUAVwUAwwUA1gUA4AYALwYA4gYAmQcAiQcA+gcAzgUA/gcA7AUAzAcArwcApwoAGQsAlAsAhQsAnwsASAwARQwA2A0ATAwASwwAmQ0AHw0Awg0AlQ8Aog8AtQsAnwsAXQ8AvwsARw8AShUA1Q8ARQ8Afw8ADRYAiRgAVxcAIhcAsxgALRcAORoAGBoAsxsAMBsAYx4APBcANRsAIxcAgB4A7h8AYRcA/B8Afx8AfCwAoR8AexcAVRcAWhcAph8Aqy4ACjEAaSwAaTYAJzEAAzEAQy4AYjYAZTEAJDEAOzEAETEAaDYAOzQAUjwA/D4AbC4A2j8A+D4Aey4A4j4AxTwAcj0AwFgA+D0AqS4Afj4AbVUAglwAcT0Aez4AQjwA11gATj8AAGIAcD0AslwAllwAsFwART8AsVwAbS4AEDEAaC8AkFwApnwAiHwABGIAyGIApngAhnkA1XkArbEAiXkAebAA3VwA1KoA6F0AzX0Ah3kAZ10AmV0AHbkA8XwAm10A13kAe7AAhVwAml0AzH0Av34Azn0A+30AwH4AGn0AB3oAhFwAccQA8nwA77oA0rkA610A1nsARbgAmF0AGrkA6LoA4MQAMdwAPfkAzrsA0tEAqfcAudkAy7sAALkA16oAvboA4cQAb/QAiMUAi8UA5mABz7sAw7oARfkAo/cAwdEAjvsApPcAjPsADPQAc8QAcv0AzbsA+v8AQPkAybsAqPcA7aEBxbsAb/IB/WMBx2AB9aEBR/kA/GMBs1QB9v8A9mMB6WAB8KEBuboAuroAhnABA7kAdf0ACPMA83YB/2MBff0AeLsB+2MB24gB96EBslQB/XIB9GMBc7sB/3IBvLoAffkA86EBbbsB1f8B9KEBcvIBgHMBgnMB5/8ByLoAxLsA04gB4GABe/0AX3IB9XIBebsB2foBafIB0IgBxLoAxboAhRED0ogBzIgBhxED/ucD0YgBbLsBaPIB0voB2f8B6qEBaLsBy/oBsv0DGugBzogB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zfoBeQ8AvdkATRUAxrsA0g8A52ABKxcAy4gBXhcAdv0AXBcAcbsBnxgA7qEBJB8A9qEBpxsAyrsAfR8A//8ALh8AZbsBtRsA+XIB7x8AbPIBPh8Ad/0AYhcAbrsB+R4A/HIBoB8AtyoASi4AZ/IBsx8A2v8BQi4AATEAgHcBPTEAdTQAhHcBJjEAz/oBUTwAg3cBQD4A5f8BYzYA4P8Bjz4AbfIBPDQAwTwA/XYBRT4AwC4AYT8A7j0A2D8APlgARS4AWT4AAj0A6FwAaFUA/nYBaS8A2PoBwVgAg1wA5v8BcWIAHG4Ax2IA4WgAL1UAZGgAZmgAmW4AvFwApXwAoXgAglwAz30AO2IAPmIA6GgANnoAnF0Ad7AA83wANHoApHwAGX0A0nkAHH0A2XsASrgAlPsA1aoAMNwA83sA7roAerAAcsQAHrkAutkAn10A/tAAxrkAh1wATvEA7boALrkAA/EAxLkAkfsAu9kAq7EAjcUA/v8AO/kAQfkA6roAH7kAzPUAv9kAQ/kABPEAYPIBkvsAP/kApvMAx7oAq/cAxroAg3MBbf0A6boAbv0AT+cByogBJ/IBk/sAkPsA9/8AhXABg3AB4WABhHABPvkA4mABxmAB8aEBb7sBhHMBcP0AY/IB1YgBpnMBzvUA8mMBcf0A0v8BxGAB1P8B08cCdLsB",
			"XwF6AEwAPQApACoAGAAeABYAEwALAAkACgAIAAUABQAEAAUABQADAAMAAwADAAMAAwADAAIAAgADAAIAAgACAAMAAwACAAIAAgADAAIAAgACAAIAAgACAAIAAgACAAIAAgACAAIAAgACAAIAAQABAAIAAgABAAIAAQACAAIAAgACAAIAAgABAAIAAQABAAEAAQABAAEAAQABAAEAAQACAAIAAQACAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEA" ),
		new( "DAYCAwQEBQUFBgYGBgYHBwcHBwgICAgICAkJCQkJCQkKCgoKCgoKCwoLCwsLDAwMDAwMDAwMDAwMDA0NDQ0NDQ0NDg4ODg4ODg4ODg4PDw8PDw8PDw8QEBAPDw8PDxAQDxAQERAQEBESEhEREREREREREQQGBwgICAkJCgoKCgoKCwsLCwsLCwwMDAwMDAwMDA0NDQ4NDg4ODQ0ODhAQDxAQEA8QEBAQEBAQEBAREBAQEBERERIQBQgJCgoKCwsMDAwMDAwNDQ0NDQ0NDQ4ODQ4ODQ4ODw4PDw8QDxAQDw8PEhISERIREQYJCgsLDAwNDQ0NDg4ODg4ODg4PDw8QDw8PDw8PEBAPEBAQEBESERAQEAcKCwwMDQ0ODg4ODw4PDw8QDw8PDxAQEBEQERAPEBAQEBIRERMTEhAHCwwNDg4PDxAQDxAQDxAQEBAQEBAREBEREBESEBEREQgLDQ4ODw8QEBAQEBAQEBEREBERERESEhIREQgMDg4PDxARERAQEREUEQkMDhAQEBEVEhEJDQ8QEAoNEAoOEAsPEAsPEQsPDA8MEAwQDRANDQ0ODg0ODg4PDw4PDw8PDw8PEBEQEBAQERAREBIREREQEREQEhEVERIREhESERERERM=",
			"AQ8AHgAAAAAABAAABgAADQAACgAAFwAAHQAAFwAALAAAMQAAOQAAPgAAOQAAWgAAZgAAcAAAewAAcAAAdwAArwAAyQAA8gAA9AAAsgAA4wAAWwEAXQEAgQEAnQEA4wEAxQEAtQIA2wIAOAMAwwMAzAMA8AMAzQIA+gMAoQMAtAUAVwYAqwcATQcATAcAwQoAxQoAawcAqAwABA8AAA8A4w8APA8AEA8AOQ8A5g8AJg4AkA4AxRYAJxgAVBkAxRUAWBkAih8AShwADysAQSsADisAxjMAUDAATxwAiC0AXDAAGDwATysAwiwARzoAgFYAnVYAQmQAQ2QARmQAbmUARGQAIHEAinQAusEAIn4ApnoAJX8Ap3oAIH4AG8EAGMEApXoACq0AifMAu54BrcoAQv4AQP4ANGwB5bQCZT0DMGwBrucBXOIBcIMBA+cBup4BN2wBNOIAbmwBBAAAKgAAYQAAdQAAywAA/wAAkAEA6wEA0QEAuQIABwMAOQMAPwMA+wMAtAMADAYAeQYARQYAfQYAigcA4wcASQcAxAoA0goA4woAEAwAFgwA0QoA9AwA4g8AhhUAnQ4A8RkAZBYAJh4AOB0ATSsAxTMAwh8Awx8AKB0AHTwAjlkAlPAApHoAOK0ADKwAGsEA6nkAgcgARP4ANbYADawAHrYAh1kAIXEAgvMAh/MAN+IAR/4Ag/MAkfAAhfMAM+IA7oIBuJ4BPmYBk/AAFAAAWAAAWQEAZwEAAAMA1AMAtQUAnQcAagcAZwsAYAsABQ8A8AwAFw8AlQ4AIhgAExkAwhYALxgAWRkAyx8AJx4AQBwAxzMAex4ASRwAiS0AIx4AYBYAEj8AxiwA4TMANFsAmmAAaWUAiHQAIX4AX88ALHEAnTgAz2cAKH8AP2YBZz0DPWYBXeIBq8EDRFwBNmwBHwAA7AAAIwMAsgUAnwcAwgoAFg8Ang4AVhkADx4A6hkAZhYAiSsAAisAjC0AGzwAGTwAtTIAnD8AzywAlzgANVsAAq0AKX8AQWQAhDgAiHgATngAaGUAu8EAhlkAzGcASf4ASP4AvMEAQf4AcYMBPGYBMeIAHnEACa0AkvAALQAA2wEAgQcAGgwAVQ8AgBUAqB4Amy0ArzIAFj8AHDwANHgARTwAnDgAzmcARWQAucEAiXgAOn8AT3gAK38AC60AkPAAHcEATukAH3EA8ekAjvMA6XkAA60Am/AArsoARv4A5rQC8OkAtp4BwXoGwHoGZj0DiPMAcQAAoAMAqQwAKRgAOR0AQysAxCwAVGUAmvAAH7YAzWcAHHEANrYAKn8ANLYAH8EAXs8AHbYAa/AAq8oAvsEATOkAmfAA7YIBT+kAGcEAMuIA5LQCivMAtJ4BX+IBTekAtwAAhQcAzBYAUTAAxDMAb2UAkTgAHXEAr8oAl/AAiXQAmPAAgMgAqsoAhvMAt54Bb2wBhPMA6IIB6YIBMOIAAOcBYj0DYz0DZD0DM2wBFuIA/QAAFQwAZRYASjwAO38AlngAHMEAFeIAMmwBi/MAjfMA6oIBAecB3xIHRlwBlAEA4A8AEz8Ai3QAlvAAgM8AXuIBvSUOYT0DMWwB+QEAEhkAEFcA0PMAv8EAAQMAJB4ACK0AzQMAQRwAvcEAYwUAUjoA0fMAcAUAziwAF+IAewYAXWUASwcAR2QAEgwA+3QACA8AHLYAIg4AQ/4AxxYANhgA8hkAQxwAPx0Azx8ATCsATDAAtjIARjoAB1YAFz8AxSwAm2AAXGUAI34AwWcAJn8AJ38AlfAA8+kAgc8AHsEArMoAj/MA8ukA+nQANuIARf4AKMQBNeIA74IBtZ4B1vMA7IIBNWwBjPMA57QCR1wBvCUOAucBtsQBWuIAqsEDRVwBKcQBuZ4Br+cB64IB1OABbokD",
			"cQBEADEAKgAoACAAGwAPAAoABQADAAMAAwADAAIAAgACAAIAAgABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQA=" ),
		new( "CgQCBAQFBQUFBgYGBgYGBwcHBwcHBwcHBwgICAgHCAgICAgICAkJCQkJCQkJCQkJCQkKCQoKCgoKCQoKCgoKCgoKCwsKCgsLCgsLCwsLDAwMDAwMCwsLDAwMDAwMDAwMDAwMDAwMDA0NDQwMDQ0NDAwMDAwNDQ0NDQ4ODg4NDQ0NDQ4ODg4ODg8ODg4ODg4NDg4ODg4ODw4PDg8PDw8PDxAPDw4PEA8ODg8ODg8ODw8PEA8REA8PDw8QEBAQEQ8QDhAQERAQEBAQDw8PEBAQEBEPDw8PEA8PBAcICAkJCQoKCgoKCgoLCwsLCwsLCwsMDAsLCwwMDAwMDAwMDQ0NDQwNDg4PDw4ODg4ODg4PDg4ODw8PDg4PDw8QEBIRDw8PBgkKCgsLDAwMDQwMDA0NDQ0NDQ0NDQ0ODg4ODg4ODg8PDw4ODxAPDg4PBwoLDA0NDQ4ODg4ODg4ODw8PDw8ODxAPDxAPDw8QDxASEQ8PEBARDwgLDQ0ODw4QDxAPDw8PDw8RDwkMDg8KDQ4PCg0LDgsOCw8MDwwMDQ8NDg0ODg4ODg8PDw8ODw8QEBAPEBAPEBEQ",
			"RwMACwAAAQAAAQAADAAABAAAEAAAFQAAHwAACwAAIwAAJgAAKQAANQAANwAAAQAAFQAAGgAAHQAAHAAAHgAATgAASQAAUQAAeAAABAAAAAAACAAADQAAewAABQAAMgAAlQAAkQAAlgAAoQAA2QAAAwAAGQAAYQAAZgAAYAAAFwAADgAAYwAAoAEAtwEA5gEA5wEAtgEAGAAA6AEAOAAAMQAABQAAPQAAJwAA6gEAGgAAxQAA+QAA/wAA2wAAUAIA/AAAXAIACAAAdQAA1wMA0wMAsAEAfAAAygMANgAAiQEApgQAogQA+wQAwAAAfwAAmgAAEQMAbgAAmwAAjAYAwAYAhAQAEgAAwwAATwkAeQkA+QkACQ0Apg0AqA0AAQkAwQAAcwMACA0A+gkAiw0AhQ0Ahg0A3wAA4gYAzgAAJA8A/gkA9wEAwQcAzwAA/AkA/wkAiQ0AqQ0A/QkA+AEANhoAjBIAnRIANxoAlgEA6gMAiw8Akw0ARR4AWB4ASx4AWR4A8RMACQMAZQIACAMAOiQA4ScAiQ8AJAMAvDwAhjwAlTYAPCQAOyQAPiQASh4ApQMAaDQAKDQAhDwA4CcA4iUAgBgAlwEAJQMAtzwAHnkA7AcAdWwAyAQAx0sAxgQAgwkAHkgAUxsAGyUAWBsAhAkAqE8AuzwAig8AIgMAajQAPSQAJgMAaTQAH0gAHUgARgcAMpAAUBsAEx0A5NgAG0gAdGwAa3kAaXkAhQkA49gAhgkAog8AARMAfGwAhwkAuDwAr/QAiA4AwLEBzg8A6zMAaj8AaT8Azw8AH3kAyQQAcUgAzQ8AggkAzA8Aow8AEh0AbHkARxsAIQMAankA4tgAckgAc0gADgAAFAAACgAAoAAAEgAAfQAAogEAOwAAXwIA3QAAfAIAQwMAaAMAawMAPgAA+gEAhQQAswEAfwAAsQEAngEAugQArQcAOQMAZgAApAcAkwcAxgYAfgAA8QAAcgMA+wkAgw0Aig0ARwkA9AkA0AEACRsASxsA7AcA4QMAygAA7AMAOSUAqU8AVxsAKTQAKj0Alw0ApwMAwA0Alg0AwQ0A6wcAujwAQwwAQQwAUhsA7wcAIwMAuTwAgzwA0AcA7QcAf2wAM5AAbD8Ag2MDXekBeGwARwcAURsAIgAAFgAAOQAAUgIAeQAAhgQAOAMAaQMAiA0AJgAAhw0ASw8Agg0AJwAA4QEAFRoAxwcA8BIA4AEA0AYAFhoARB4AXx4AkDYAkA0AQgwArw0Akg0AgA8A+wwALzQAf0gARhsAaHkAlQ0AkQ0AVRsAaD8AxksAvTwAgQ8AIAMAaQAA/gAA1QYAPwMA3gAAxgcAQB4AlA0AiA8AjjwAlDYArg0ArQ0AZwIApgMAJwMAfkgA7gcASQcAxwQAkjYAVhsA0Q8AVnoAd2wAMZAASAcAemwAbXkA6jMAdmwA0A8AgmMDF+QBRQcAr08A4dgAaz8AXOkBrU8AngAAvQQAfAYACBsA6wMARRsAkTYA5dgABHkAgQkA6gcA9BkAfWwAq08ArE8AfmwAABMAe2wAbwAA9wMAhTwAxAQAHgAA4QYAkzYARBsAQQIARh4AnQEAZgIAuwQAOCUArAcAVBsAAgkAcEgApw0AAAkAhQEAeWwA4wYA6QMAlB4A7QMA8gMALjQAazQAGiUAxQQAgRgAHEgAWRsAhzwArk8A6QcAbT8ACvIAMJAAqk8A5tgAbz8AGkgAbj8AFuQB59gA",
			"1gBIACoAKAASAAQABAACAAIAAgACAAIAAQABAAIAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQABAAEAAQA=" ),
		new( "EhISEhMTExMTExMTExMTExMTExITEhEREBEQEBAQDw8ODg4ODg4NDQwMDAsMCwoKCgkJCAgIBwYGBQQDAQQEBQYGBwcICAkJCgoKCwsLCwwMDQ0NDg4QDxAPEhMTExMTExMTExMTExMTExMTExMTExMTExMTExMTEw==",
			"6P8D5v8D5/8D5f8D9f8H8f8H7f8H9v8H7v8H7/8H8P8H/P8H/f8H//8H/v8H9/8H+P8H+/8H+f8H5P8D+v8H4/8D7/8B8P8B9f8A7v8B8v8A8/8A9P8A8f8A9n8A938A+T8A9T8A9z8A8z8A9j8A8j8A9x8A9R8A+Q8A9w8A9g8A+QcA9A8A+AcA+QMA9wMA9QMA+AEA9wEA+gAA+AAA9gAAeQAAOgAAOAAAGgAACwAABAAAAAAACgAADAAAGwAAOQAAOwAAeAAAegAA9wAA+QAA9gEA+QEA9AMA9gMA+AMA9QcA9AcA9gcA9wcA9Q8A+A8A9B8A9h8A+B8A+D8A9D8A8P8A9H8A9v8A9X8A4v8D2f8H2v8H2/8H3P8H3f8H3v8H2P8H0v8H0/8H1P8H1f8H1v8H8v8H3/8H5/8H6P8H6f8H6v8H6/8H5v8H4P8H4f8H4v8H4/8H5P8H5f8H1/8H7P8H9P8H8/8H",
			"" ),
		new( "CgwKDQkNCQgHBQUEBAMDAwQDBAQFBQYIBwoICgkICQkNCg0NDQ==",
			"AwAA5wIAAQAAzQUAXQAAyQUAXgAAAwAAFgAACwAAAQAABgAAAQAABgAABAAABQAABAAABwAAAwAABwAABAAACgAACgAAAgAAAwAAAAAABQAAAgAAXwAABAAAAwAAAgAAyAUAuAAAygUAywUAzAUA",
			"" ),
	];
}
