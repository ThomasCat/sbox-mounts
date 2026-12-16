using IWEngine.Formats;

namespace IWEngine;

/// <summary>An .iwi image from the archives.</summary>
sealed class TextureLoader( string file ) : ResourceLoader<IWGameMount>
{
	WeakReference<Texture> _made;

	public string File => file;
	/// <summary>Whether its texture is about, and would be given again instead of being made anew.</summary>
	public bool Loaded => _made is not null && _made.TryGetTarget( out var texture ) && texture.IsValid();

	protected override object Load()
	{
		var image = Host.ReadImageFile( file );
		var texture = image is null ? null : TextureUtil.Create( image );
		_made = texture is null ? null : new WeakReference<Texture>( texture );
		return texture;
	}
}

/// <summary>An image whose pixels are stored in a zone.</summary>
sealed class ZoneTextureLoader( string name ) : ResourceLoader<IWGameMount>
{
	protected override object Load()
	{
		if ( !Host.Find( XAssetType.Image, name, out var zone, out var address ) ) return null;
		var image = zone.ReadImage( address );
		return image is null ? null : TextureUtil.Create( image );
	}
}

static class TextureUtil
{
	static readonly ushort One = BitConverter.HalfToUInt16Bits( (Half)1f );

	/// <summary>The light a stored display value stands for.</summary>
	internal static readonly float[] Linear = Enumerable.Range( 0, 256 ).Select( i => i / 255f ).Select( c => c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f ) ).ToArray();
	static readonly ushort[] LinearHalf = Halves( Linear ), SquaredHalf = Halves( Enumerable.Range( 0, 256 ).Select( i => i / 255f * (i / 255f) ) );

	static ushort[] Halves( IEnumerable<float> values ) => values.Select( v => BitConverter.HalfToUInt16Bits( (Half)v ) ).ToArray();

	/// <summary>Stored display colours as the light they stand for, in halves, with nothing see-through.</summary>
	/// <param name="squared">Takes that light to be the square of the colour, as the later games do.</param>
	public static byte[] ToLinearHalf( byte[] rgba, bool squared = false )
	{
		var light = squared ? SquaredHalf : LinearHalf;
		var linear = new byte[rgba.Length * 2];
		for ( int i = 0; i < rgba.Length; i++ )
		{
			ushort half = (i & 3) == 3 ? One : light[rgba[i]];
			linear[i * 2] = (byte)half;
			linear[i * 2 + 1] = (byte)(half >> 8);
		}
		return linear;
	}

	public static Texture Create( IwiImage image )
	{
		if ( image.Faces == 6 )
		{
			// a sky: the sky shader reads its cube as linear light, so the stored display values are converted, and kept
			// as halves so the dark end does not band
			var linear = ToLinearHalf( image.ToRgba() );
			return Texture.CreateCube( image.Width, image.Height, ImageFormat.RGBA16161616F ).WithData( linear, linear.Length ).Finish();
		}

		if ( image.Format != PixelFormat.Rgba8 )
		{
			// the file's level order, smallest first, is the order texture data is given in; only a static texture keeps its own levels
			var builder = Texture.Create( image.Width, image.Height, CompressedFormat( image.Format ) ).WithStaticUsage().WithData( image.Data );
			if ( image.Levels > 1 ) builder = builder.WithMips( image.Levels );
			return builder.Finish();
		}

		return Texture.Create( image.Width, image.Height ).WithData( image.ToRgba() ).WithMips().Finish();
	}

	static ImageFormat CompressedFormat( PixelFormat format ) => format switch
	{
		PixelFormat.Dxt1 => ImageFormat.DXT1,
		PixelFormat.Dxt3 => ImageFormat.DXT3,
		_ => ImageFormat.DXT5,
	};

	public static Texture Create( EmbeddedImage image )
	{
		if ( image.Cube || image.Width <= 0 || image.Height <= 0 ) return null;
		var rgba = ToRgba( image );
		return rgba is null ? null : Texture.Create( image.Width, image.Height ).WithData( rgba ).WithMips().Finish();
	}

	/// <summary>The largest level of a zone's image, which comes first in its data.</summary>
	public static byte[] ToRgba( EmbeddedImage image )
	{
		int kind = image.DxtKind;
		if ( kind == 0 ) return image.ToRgba();

		var format = kind switch { 1 => PixelFormat.Dxt1, 3 => PixelFormat.Dxt3, _ => PixelFormat.Dxt5 };
		int size = ImageData.MipSize( format, image.Width, image.Height );
		if ( image.Data.Length < size ) return null;
		return Dxt.Decode( format, image.Data.AsSpan( 0, size ).ToArray(), image.Width, image.Height );
	}
}

/// <summary>
/// The cube a level's reflection probe holds. The game stores each face with its own chain of smaller levels, red first,
/// which rougher surfaces reflect; the engine wants the levels smallest first, each with its six faces. The level's first
/// probe is not one of the game's: it is made from the sky, for everywhere no other probe reaches.
/// </summary>
sealed class ProbeTextureLoader( string zoneName, string worldName, int index ) : ResourceLoader<IWGameMount>
{
	const int Size = 64, Levels = 7;

	protected override object Load()
	{
		var loaded = Host.GetZone( zoneName );
		if ( loaded is null || !loaded.Assets.TryGetValue( IWGameMount.Key( XAssetType.GfxWorld, worldName ), out var address ) ) return null;
		if ( index == 0 ) return SkyProbe( loaded.Zone, address );

		var probes = loaded.Zone.ReadProbes( address );
		if ( index >= probes.Count ) return null;
		return GameProbe( loaded.Zone, probes[index].Image, Path, false, Host.LightsTruly );
	}

	/// <summary>
	/// A probe of the game's as a cube, either as it is stored, for the level's own shader, or in the true brightness the
	/// engine's lighting wants. In Call of Duty 4 its alpha says how bright its colour really is, and the game's shaders
	/// multiply the two. Since, the alpha is the same pattern in every probe and means nothing, and the colour is squared.
	/// </summary>
	internal static Texture GameProbe( Zone zone, uint imageAddress, string name, bool stored, bool squared )
	{
		var image = zone.ReadImage( imageAddress );
		if ( image is null || !image.Cube || image.Format != 0x15 || image.Width != image.Height ) return null;

		int levels = 0, faceBytes = 0;
		for ( int size = image.Width; size > 0; size >>= 1, levels++ ) faceBytes += size * size * 4;
		if ( image.Data.Length < faceBytes * 6 )
		{
			// only the largest level of each face
			levels = 1;
			faceBytes = image.Width * image.Width * 4;
			if ( image.Data.Length < faceBytes * 6 ) return null;
		}

		var data = new byte[faceBytes * 6];
		int written = 0;
		for ( int level = levels - 1; level >= 0; level-- )
		{
			int size = image.Width >> level, bytes = size * size * 4, before = 0;
			for ( int l = 0; l < level; l++ ) before += (image.Width >> l) * (image.Width >> l) * 4;
			for ( int face = 0; face < 6; face++ )
			{
				Buffer.BlockCopy( image.Data, face * faceBytes + before, data, written, bytes );
				written += bytes;
			}
		}
		// stored blue first
		for ( int i = 0; i + 3 < data.Length; i += 4 )
		{
			int a = stored || squared ? 255 : data[i + 3];
			byte blue = data[i];
			data[i] = (byte)(data[i + 2] * a / 255);
			data[i + 1] = (byte)(data[i + 1] * a / 255);
			data[i + 2] = (byte)(blue * a / 255);
			if ( !stored || squared ) data[i + 3] = 255;
		}
		// eight bits are too few for what is dark
		if ( !stored ) data = TextureUtil.ToLinearHalf( data, squared );

		var builder = Texture.CreateCube( image.Width, image.Width ).WithName( name ).WithFormat( stored ? ImageFormat.RGBA8888 : ImageFormat.RGBA16161616F ).WithStaticUsage();
		if ( levels > 1 ) builder = builder.WithMips( levels );
		return builder.WithData( data, data.Length ).Finish();
	}

	/// <summary>
	/// The sky as a probe: shrunk, with each smaller level blurred wider, as the reflections of rougher surfaces are.
	/// </summary>
	Texture SkyProbe( Zone zone, uint world )
	{
		var name = zone.SkyImage( world );
		var sky = string.IsNullOrEmpty( name ) || !Host.FileExists( $"images/{name}.iwi" ) ? null : IwiImage.Decode( Host.ReadFile( $"images/{name}.iwi" ) );
		if ( sky is null || sky.Faces != 6 || sky.Width != sky.Height ) return null;
		var rgba = sky.ToRgba();

		// linear light, averaged down to the probe's size
		int step = Math.Max( 1, sky.Width / Size ), top = sky.Width / step;
		var level = new float[6 * top * top * 3];
		for ( int face = 0; face < 6; face++ )
			for ( int y = 0; y < top; y++ )
				for ( int x = 0; x < top; x++ )
				{
					float r = 0, g = 0, b = 0;
					for ( int sy = 0; sy < step; sy++ )
						for ( int sx = 0; sx < step; sx++ )
						{
							int i = ((face * sky.Width + y * step + sy) * sky.Width + x * step + sx) * 4;
							r += TextureUtil.Linear[rgba[i]]; g += TextureUtil.Linear[rgba[i + 1]]; b += TextureUtil.Linear[rgba[i + 2]];
						}
					int o = ((face * top + y) * top + x) * 3;
					float scale = 1f / (step * step);
					(level[o], level[o + 1], level[o + 2]) = (r * scale, g * scale, b * scale);
				}

		var chain = new List<(int Size, float[] Pixels)> { (top, level) };
		while ( chain[^1].Size > 1 ) chain.Add( Halve( chain[^1].Size, chain[^1].Pixels ) );

		// the smallest levels are what the roughest surfaces reflect: each texel gathers a wide lobe of the sky
		var source = chain[Math.Min( 2, chain.Count - 1 )];
		for ( int l = 3; l < chain.Count; l++ )
		{
			float roughness = MathF.Min( 1, l / (float)(Levels - 1) ), alpha = roughness * roughness;
			chain[l] = (chain[l].Size, Gather( source.Size, source.Pixels, chain[l].Size, MathF.Max( 1, 2 / (alpha * alpha) - 2 ) ));
		}

		int total = chain.Sum( c => c.Size * c.Size * 6 * 8 ), at = 0;
		var data = new byte[total];
		ushort one = BitConverter.HalfToUInt16Bits( (Half)1f );
		for ( int l = chain.Count - 1; l >= 0; l-- )
		{
			var pixels = chain[l].Pixels;
			for ( int i = 0; i < pixels.Length; i += 3 )
			{
				for ( int c = 0; c < 4; c++ )
				{
					ushort half = c == 3 ? one : BitConverter.HalfToUInt16Bits( (Half)pixels[i + c] );
					data[at++] = (byte)half;
					data[at++] = (byte)(half >> 8);
				}
			}
		}
		return Texture.CreateCube( top, top, ImageFormat.RGBA16161616F ).WithName( Path ).WithStaticUsage().WithMips( chain.Count ).WithData( data, data.Length ).Finish();
	}

	static (int, float[]) Halve( int size, float[] pixels )
	{
		int half = size / 2;
		var result = new float[6 * half * half * 3];
		for ( int face = 0; face < 6; face++ )
			for ( int y = 0; y < half; y++ )
				for ( int x = 0; x < half; x++ )
					for ( int c = 0; c < 3; c++ )
					{
						int i = ((face * size + y * 2) * size + x * 2) * 3 + c;
						result[((face * half + y) * half + x) * 3 + c] = (pixels[i] + pixels[i + 3] + pixels[i + size * 3] + pixels[i + size * 3 + 3]) * 0.25f;
					}
		return (half, result);
	}

	/// <summary>The direction a cube's texel faces: faces run +x, -x, +y, -y, +z, -z.</summary>
	static Vector3 Direction( int face, float u, float v ) => (face switch
	{
		0 => new Vector3( 1, -v, -u ),
		1 => new Vector3( -1, -v, u ),
		2 => new Vector3( u, 1, v ),
		3 => new Vector3( u, -1, -v ),
		4 => new Vector3( u, -v, 1 ),
		_ => new Vector3( -u, -v, -1 ),
	}).Normal;

	static float[] Gather( int sourceSize, float[] source, int size, float power )
	{
		var directions = new Vector3[6 * sourceSize * sourceSize];
		var weights = new float[directions.Length];
		for ( int face = 0; face < 6; face++ )
			for ( int y = 0; y < sourceSize; y++ )
				for ( int x = 0; x < sourceSize; x++ )
				{
					float u = (x + 0.5f) / sourceSize * 2 - 1, v = (y + 0.5f) / sourceSize * 2 - 1;
					int i = (face * sourceSize + y) * sourceSize + x;
					directions[i] = Direction( face, u, v );
					// texels toward a face's corners cover less of the sphere
					weights[i] = MathF.Pow( 1 + u * u + v * v, -1.5f );
				}

		var result = new float[6 * size * size * 3];
		for ( int face = 0; face < 6; face++ )
			for ( int y = 0; y < size; y++ )
				for ( int x = 0; x < size; x++ )
				{
					var toward = Direction( face, (x + 0.5f) / size * 2 - 1, (y + 0.5f) / size * 2 - 1 );
					float r = 0, g = 0, b = 0, sum = 0;
					for ( int i = 0; i < directions.Length; i++ )
					{
						float facing = Vector3.Dot( toward, directions[i] );
						if ( facing <= 0 ) continue;
						float weight = MathF.Pow( facing, power ) * weights[i];
						r += source[i * 3] * weight; g += source[i * 3 + 1] * weight; b += source[i * 3 + 2] * weight;
						sum += weight;
					}
					int o = ((face * size + y) * size + x) * 3;
					if ( sum > 0 ) (result[o], result[o + 1], result[o + 2]) = (r / sum, g / sum, b / sum);
				}
		return result;
	}
}

/// <summary>A wav or mp3 file from the archives, which may go round and round.</summary>
sealed class SoundLoader( string file, bool loop = false ) : ResourceLoader<IWGameMount>
{
	protected override object Load()
	{
		var data = Host.ReadFile( file );
		if ( data is null || data.Length == 0 ) return null;
		if ( PathUtil.Extension( file ) == ".mp3" ) return SoundFile.FromMp3( Path, data, new SoundFile.LoadOptions { Loop = loop } );

		if ( Xwma.IsXwma( data ) )
			return Xwma.Decode( data, out int rate, out int channels ) is { Length: > 0 } samples
				? SoundFile.FromPcm( Path, samples, new SoundFile.PcmOptions { Channels = channels, Rate = (uint)rate, Bits = 16, Loop = loop } ) : null;
		var info = Wav.Parse( data );
		if ( info is null ) return null;
		// A few files have a marker left in them by whoever recorded them. The engine takes one to mean the sound goes round
		// for ever, while the game goes only by the alias, so a man's dying cry would never end.
		foreach ( int at in info.CueAt ) "junk"u8.CopyTo( data.AsSpan( at ) );
		return info.Encoding switch
		{
			WavEncoding.Pcm => SoundFile.FromWav( Path, data, new SoundFile.LoadOptions { Loop = loop } ),
			WavEncoding.MsAdpcm => SoundFile.FromPcm( Path, Adpcm.Unpack( data, info ), new SoundFile.PcmOptions { Channels = info.Channels, Rate = (uint)info.SampleRate, Bits = 16, Loop = loop } ),
			WavEncoding.Mp3 => SoundFile.FromMp3( Path, data.AsSpan( info.DataOffset, info.DataLength ), new SoundFile.LoadOptions { Loop = loop } ),
			_ => null,
		};
	}
}

/// <summary>A sound whose samples are stored in a zone.</summary>
sealed class ZoneSoundLoader( string name, bool loop = false ) : ResourceLoader<IWGameMount>
{
	protected override object Load()
	{
		if ( !Host.Find( XAssetType.LoadedSound, name, out var zone, out var address ) ) return null;
		var sound = zone.ReadSound( address );
		if ( sound is null || sound.Format != 1 || sound.Channels is < 1 or > 2 || sound.Rate <= 0 ) return null;
		return SoundFile.FromPcm( Path, sound.Samples, new SoundFile.PcmOptions { Channels = sound.Channels, Rate = (uint)sound.Rate, Bits = sound.Bits, Loop = loop } );
	}
}

/// <summary>A material from a zone.</summary>
sealed class MaterialLoader( string name ) : ResourceLoader<IWGameMount>
{
	protected override object Load() => Host.CreateMaterial( name, Path );
}

/// <summary>An XModel from a zone.</summary>
sealed class ModelLoader( string name ) : ResourceLoader<IWGameMount>
{
	protected override object Load()
	{
		if ( !Host.Find( XAssetType.XModel, name, out var zone, out var address ) ) return null;
		return ModelBuild.Create( Host, zone, address, Path, Host.Sway( name ) );
	}
}
