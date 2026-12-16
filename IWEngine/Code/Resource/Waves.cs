using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// The sea a water material's waves are cut from, as R_UploadWaterTexture simulates it: a small square of waves of every
/// length, each with a height and a speed the level came with, turned into the height of the water by a Fourier transform
/// as time passes. The square repeats, and the shader lays three sizes of it over each other.
/// The game does it anew every frame. Here it is done once, for a stretch of time that ends as it began, and the shader
/// goes through it: each wave's speed is moved by a hair so that it goes round a whole number of times.
/// </summary>
sealed class Waves
{
	static readonly Dictionary<WaveData, Texture> _made = [];
	static Texture _flat;

	/// <summary>Levels of detail, each half the size of the one before it.</summary>
	const int Levels = 6;

	/// <summary>How many pictures of the sea there are, and how many go by in a second. The fastest waves go round twice in one.</summary>
	const int Frames = 256, Rate = 16;

	readonly WaveData _data;
	readonly int _size;
	readonly float[] _real, _imaginary, _turnCos, _turnSin, _rowReal, _rowImaginary;
	readonly int[] _swap;

	/// <summary>How the shader is to read the waves: points across, levels, pictures, and pictures a second.</summary>
	public static Vector4 Shape( WaveData data ) => new( data.Size, Levels, Frames, Rate );

	/// <summary>Water without a wave, for a material that came without them.</summary>
	public static Texture Flat => _flat.IsValid() ? _flat : _flat = Texture.CreateArray( 1, 1, 1, ImageFormat.I8 ).WithData( new byte[] { 0 } ).Finish();

	/// <summary>The pictures of a sea, which every material made from the same one of the game's shares.</summary>
	public static Texture Of( WaveData data )
	{
		lock ( _made )
		{
			if ( !_made.TryGetValue( data, out var texture ) || !texture.IsValid() ) _made[data] = texture = new Waves( data ).Draw();
			return texture;
		}
	}

	Waves( WaveData data )
	{
		_data = data;
		_size = data.Size;
		int bits = System.Numerics.BitOperations.Log2( (uint)_size );
		_real = new float[_size * _size];
		_imaginary = new float[_size * _size];
		_rowReal = new float[_size];
		_rowImaginary = new float[_size];
		_turnCos = new float[_size / 2];
		_turnSin = new float[_size / 2];
		for ( int i = 0; i < _size / 2; i++ ) (_turnSin[i], _turnCos[i]) = MathF.SinCos( MathF.Tau * i / _size );
		_swap = new int[_size];
		for ( int i = 0; i < _size; i++ )
			for ( int b = 0; b < bits; b++ )
				if ( (i >> b & 1) != 0 ) _swap[i] |= 1 << bits - 1 - b;
	}

	Texture Draw()
	{
		// the engine keeps the smallest level first, with every picture of one level together
		int levels = Math.Min( Levels, System.Numerics.BitOperations.Log2( (uint)_size ) + 1 );
		var starts = new int[levels];
		int total = 0;
		for ( int level = levels - 1; level >= 0; level-- )
		{
			starts[level] = total;
			total += (_size >> level) * (_size >> level) * Frames;
		}

		var heights = new byte[total];
		for ( int frame = 0; frame < Frames; frame++ )
		{
			Simulate( frame );
			for ( int level = 0, size = _size; level < levels; level++, size /= 2 )
			{
				if ( level > 0 ) Halve( size );
				int at = starts[level] + frame * size * size;
				for ( int i = 0; i < size * size; i++ ) heights[at + i] = (byte)_real[i];
			}
		}
		// the engine makes none of this format with levels unless it is told it may change
		return Texture.CreateArray( _size, _size, Frames, ImageFormat.I8 ).WithMips( levels ).WithSemiStaticUsage().WithData( heights ).Finish();
	}

	/// <summary>Works out the height of the water in one of the pictures, of 255, into the real numbers.</summary>
	void Simulate( int frame )
	{
		int count = _size * _size;
		for ( int i = 0; i < count; i++ )
		{
			float speed = _data.Speed[i];
			// a wave that does not move is none
			if ( speed == 0 ) { _real[i] = _imaginary[i] = 0; continue; }
			int rounds = Math.Max( (int)MathF.Round( speed * Frames / Rate / MathF.Tau ), 1 );
			var (sin, cos) = MathF.SinCos( rounds * frame % Frames * (MathF.Tau / Frames) );
			_real[i] = cos * _data.Real[i];
			_imaginary[i] = sin * _data.Imaginary[i];
		}

		for ( int y = 0; y < _size; y++ ) Transform( y * _size, 1 );
		for ( int x = 0; x < _size; x++ ) Transform( x, _size );

		for ( int i = 0; i < count; i++ )
			_real[i] = MathF.Min( MathF.Sqrt( _real[i] * _real[i] + _imaginary[i] * _imaginary[i] ) / count, 1 ) * 255.99f;
	}

	/// <summary>A Fourier transform of one line of the square, which starts at a point and steps on by so much.</summary>
	void Transform( int start, int step )
	{
		for ( int i = 0; i < _size; i++ )
		{
			int at = start + i * step;
			_rowReal[_swap[i]] = _real[at];
			_rowImaginary[_swap[i]] = _imaginary[at];
		}
		for ( int half = 1; half < _size; half *= 2 )
		{
			int turn = _size / 2 / half;
			for ( int block = 0; block < _size; block += half * 2 )
			{
				for ( int k = 0; k < half; k++ )
				{
					int a = block + k, b = a + half;
					float cos = _turnCos[k * turn], sin = _turnSin[k * turn];
					float real = _rowReal[b] * cos - _rowImaginary[b] * sin, imaginary = _rowReal[b] * sin + _rowImaginary[b] * cos;
					(_rowReal[b], _rowImaginary[b]) = (_rowReal[a] - real, _rowImaginary[a] - imaginary);
					(_rowReal[a], _rowImaginary[a]) = (_rowReal[a] + real, _rowImaginary[a] + imaginary);
				}
			}
		}
		for ( int i = 0; i < _size; i++ )
		{
			int at = start + i * step;
			_real[at] = _rowReal[i];
			_imaginary[at] = _rowImaginary[i];
		}
	}

	/// <summary>Makes the next level out of the one before it, to a size: each point is the average of four.</summary>
	void Halve( int size )
	{
		for ( int y = 0; y < size; y++ )
			for ( int x = 0; x < size; x++ )
			{
				int a = y * 4 * size + x * 2;
				_real[y * size + x] = (_real[a] + _real[a + 1] + _real[a + size * 2] + _real[a + size * 2 + 1]) * 0.25f;
			}
	}
}
