using System.Collections.Concurrent;
using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// The sea a water material's waves are cut from, as R_UploadWaterTexture simulates it: a small square of waves of every
/// length, each with a height and a speed the level came with, turned into the height of the water by a Fourier transform
/// as time passes. The square repeats, and the shader lays three sizes of it over each other.
/// </summary>
sealed class Waves
{
	/// <summary>The waves of each material with any, by its name.</summary>
	static readonly ConcurrentDictionary<string, Waves> _of = new( StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<WaveData, Waves> _made = [];
	static Texture _flat;

	/// <summary>Levels of detail the texture holds, a slice to each.</summary>
	const int Levels = 6;

	/// <summary>What the game's table of sines is looked up by: its steps to a radian.</summary>
	const float Steps = 162.97466f;

	readonly WaveData _data;
	readonly int _size, _bits;
	readonly float[] _real, _imaginary, _turnCos, _turnSin, _rowReal, _rowImaginary;
	readonly byte[] _heights;
	readonly int[] _swap;
	float _time = float.NegativeInfinity;

	public Texture Texture { get; }
	public Vector2 Shape => new( _size, Levels );

	/// <summary>Whether there is any water at all.</summary>
	public static bool Any => !_of.IsEmpty;

	/// <summary>Water without a wave, for a material that came without them.</summary>
	public static Texture Flat => _flat.IsValid() ? _flat : _flat = Texture.CreateVolume( 1, 1, 1, ImageFormat.I8 ).WithData( new byte[] { 0 } ).Finish();

	/// <summary>The waves for a material of a name. Every material made from the same one of the game's shares them.</summary>
	public static Waves For( string material, WaveData data )
	{
		if ( data is null ) return null;
		lock ( _made )
		{
			if ( !_made.TryGetValue( data, out var waves ) || !waves.Texture.IsValid() ) _made[data] = waves = new Waves( data );
			return _of[material] = waves;
		}
	}

	public static Waves Of( string material ) => material is not null && _of.TryGetValue( material, out var waves ) ? waves : null;

	Waves( WaveData data )
	{
		_data = data;
		_size = data.Size;
		_bits = System.Numerics.BitOperations.Log2( (uint)_size );
		_real = new float[_size * _size];
		_imaginary = new float[_size * _size];
		_rowReal = new float[_size];
		_rowImaginary = new float[_size];
		_heights = new byte[_size * _size * Levels];
		_turnCos = new float[_size / 2];
		_turnSin = new float[_size / 2];
		for ( int i = 0; i < _size / 2; i++ ) (_turnSin[i], _turnCos[i]) = MathF.SinCos( MathF.Tau * i / _size );
		_swap = new int[_size];
		for ( int i = 0; i < _size; i++ )
			for ( int b = 0; b < _bits; b++ )
				if ( (i >> b & 1) != 0 ) _swap[i] |= 1 << _bits - 1 - b;

		Simulate( 0 );
		Texture = Texture.CreateVolume( _size, _size, Levels, ImageFormat.I8 ).WithDynamicUsage().WithData( _heights ).Finish();
	}

	Task _work;

	/// <summary>
	/// Moves the waves on towards a time, in seconds. They are worked out on another thread, so what is shown is as of the
	/// last time this was asked; asked twice for much the same time it does nothing the second.
	/// </summary>
	public void Advance( float time )
	{
		if ( _work is { IsCompleted: false } || MathF.Abs( time - _time ) < 0.008f || !Texture.IsValid() ) return;
		if ( _work is not null ) Texture.Update3D( _heights, 0, 0, 0, _size, _size, Levels );
		_time = time;
		_work = GameTask.RunInThreadAsync( () => Simulate( time ) );
	}

	void Simulate( float time )
	{
		int count = _size * _size;
		for ( int i = 0; i < count; i++ )
		{
			float speed = _data.Speed[i];
			// a wave that does not move is none
			if ( speed == 0 ) { _real[i] = _imaginary[i] = 0; continue; }
			var (sin, cos) = MathF.SinCos( (int)MathF.Max( speed * time * Steps, 0 ) % 1024 * (MathF.Tau / 1024) );
			_real[i] = cos * _data.Real[i];
			_imaginary[i] = sin * _data.Imaginary[i];
		}

		for ( int y = 0; y < _size; y++ ) Transform( y * _size, 1 );
		for ( int x = 0; x < _size; x++ ) Transform( x, _size );

		for ( int i = 0; i < count; i++ )
		{
			float height = MathF.Sqrt( _real[i] * _real[i] + _imaginary[i] * _imaginary[i] ) / count;
			_heights[i] = (byte)(MathF.Min( height, 1 ) * 255.999f);
			// what the levels are averaged from
			_real[i] = MathF.Min( height, 1 ) * 255;
		}
		Blur();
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

	/// <summary>
	/// The levels past the finest, each the average of four points of the one before, as any picture's are. They are kept
	/// at full size, smoothed out between their points, so that one texture can be brought up to date whole.
	/// </summary>
	void Blur()
	{
		int size = _size;
		for ( int level = 1; level < Levels; level++ )
		{
			int half = Math.Max( size / 2, 1 );
			for ( int y = 0; y < half; y++ )
				for ( int x = 0; x < half; x++ )
				{
					int a = y * 2 * size + x * 2;
					_real[y * half + x] = size == 1 ? _real[0] : (_real[a] + _real[a + 1] + _real[a + size] + _real[a + size + 1]) * 0.25f;
				}
			size = half;

			float scale = (float)size / _size;
			int slice = level * _size * _size, mask = size - 1;
			for ( int y = 0; y < _size; y++ )
			{
				float v = (y + 0.5f) * scale - 0.5f;
				int top = (int)MathF.Floor( v );
				float down = v - top;
				int row = (top & mask) * size, next = (top + 1 & mask) * size;
				for ( int x = 0; x < _size; x++ )
				{
					float u = (x + 0.5f) * scale - 0.5f;
					int left = (int)MathF.Floor( u );
					float over = u - left;
					int l = left & mask, r = left + 1 & mask;
					float upper = _real[row + l] + (_real[row + r] - _real[row + l]) * over, lower = _real[next + l] + (_real[next + r] - _real[next + l]) * over;
					_heights[slice + y * _size + x] = (byte)(upper + (lower - upper) * down + 0.5f);
				}
			}
		}
	}
}
