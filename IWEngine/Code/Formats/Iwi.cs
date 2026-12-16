namespace IWEngine.Formats;

/// <summary>
/// An .iwi image (version 6 for Call of Duty 4, 8 for Modern Warfare 2). After a header of 28 bytes, or 32, the mip levels follow, smallest first; a cube map
/// stores its six faces one after another in every level.
/// </summary>
public sealed class IwiImage
{
	public int Width, Height, Faces = 1, Levels = 1;
	public PixelFormat Format;
	/// <summary>For compressed images: the levels as stored, smallest first. Otherwise the largest level as RGBA.</summary>
	public byte[] Data;

	public static IwiImage Decode( byte[] file )
	{
		if ( file is null || file.Length <= 28 || file[0] != 'I' || file[1] != 'W' || file[2] != 'i' ) return null;
		if ( file[3] is not (5 or 6 or 8) ) return null;

		// the format, the flags and the size; the later version has the flags first and in four bytes. Of the flags, 2 is
		// for the largest level alone, and one is for a cube
		bool later = file[3] == 8;
		int headerSize = later ? 32 : 28, at = later ? 10 : 6;
		int format = file[later ? 8 : 4], flags = file[later ? 4 : 5];
		bool cube = later ? (file[6] & 1) != 0 : (flags & 4) != 0;
		int width = file[at] | file[at + 1] << 8, height = file[at + 2] | file[at + 3] << 8;
		if ( width <= 0 || height <= 0 ) return null;

		var image = new IwiImage { Width = width, Height = height, Faces = cube ? 6 : 1 };
		int bytesPerPixel = 0;
		switch ( format )
		{
			case 1: bytesPerPixel = 4; break;
			case 2: bytesPerPixel = 3; break;
			case 3: bytesPerPixel = 2; break;
			case 4 or 5: bytesPerPixel = 1; break;
			case >= 6 and <= 10: return DecodeWavelet( file.AsSpan( headerSize ), image, format - 5, (flags & 2) == 0 );
			case 11: image.Format = PixelFormat.Dxt1; break;
			case 12: image.Format = PixelFormat.Dxt3; break;
			case 13: image.Format = PixelFormat.Dxt5; break;
			default: return null;
		}

		int LevelSize( int level )
		{
			int w = Math.Max( 1, width >> level ), h = Math.Max( 1, height >> level );
			return (bytesPerPixel > 0 ? w * h * bytesPerPixel : ImageData.MipSize( image.Format, w, h )) * image.Faces;
		}

		// how many levels the file holds
		int available = file.Length - headerSize, total = 0, levels = 0;
		while ( levels < 16 && total + LevelSize( levels ) <= available )
		{
			total += LevelSize( levels++ );
			if ( width >> (levels - 1) <= 1 && height >> (levels - 1) <= 1 ) break;
		}
		if ( levels == 0 ) return null;
		int start = file.Length - total;

		if ( bytesPerPixel == 0 )
		{
			image.Levels = levels;
			image.Data = file.AsSpan( start, total ).ToArray();
			return image;
		}

		// the largest level ends the file
		int top = LevelSize( 0 );
		return Plain( image, file.AsSpan( file.Length - top, top ), format );
	}

	/// <summary>An image packed as wavelets: the same plain formats, in the same order, once unpacked.</summary>
	static IwiImage DecodeWavelet( ReadOnlySpan<byte> data, IwiImage image, int format, bool mips )
	{
		if ( image.Faces != 1 ) return null;
		int channels = format switch { 1 => 4, 2 => 3, 3 => 2, _ => 1 };
		var pixels = Wavelet.Decode( data, image.Width, image.Height, channels, mips );
		return pixels is null ? null : Plain( image, pixels, format );
	}

	static IwiImage Plain( IwiImage image, ReadOnlySpan<byte> src, int format )
	{
		int pixels = image.Width * image.Height * image.Faces;
		var rgba = new byte[pixels * 4];
		for ( int i = 0; i < pixels; i++ )
		{
			switch ( format )
			{
				case 1:
					rgba[i * 4] = src[i * 4 + 2]; rgba[i * 4 + 1] = src[i * 4 + 1]; rgba[i * 4 + 2] = src[i * 4]; rgba[i * 4 + 3] = src[i * 4 + 3];
					break;
				case 2:
					rgba[i * 4] = src[i * 3 + 2]; rgba[i * 4 + 1] = src[i * 3 + 1]; rgba[i * 4 + 2] = src[i * 3]; rgba[i * 4 + 3] = 255;
					break;
				case 3:
					rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = src[i * 2]; rgba[i * 4 + 3] = src[i * 2 + 1];
					break;
				case 4:
					rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = src[i]; rgba[i * 4 + 3] = 255;
					break;
				default:
					rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = 255; rgba[i * 4 + 3] = src[i];
					break;
			}
		}
		image.Format = PixelFormat.Rgba8;
		image.Data = rgba;
		return image;
	}

	/// <summary>The largest level of every face as RGBA, faces one after another.</summary>
	public byte[] ToRgba()
	{
		if ( Format == PixelFormat.Rgba8 ) return Data;
		int faceSize = ImageData.MipSize( Format, Width, Height );
		int start = Data.Length - faceSize * Faces;
		var rgba = new byte[Width * Height * 4 * Faces];
		for ( int face = 0; face < Faces; face++ )
		{
			var decoded = Dxt.Decode( Format, Data.AsSpan( start + face * faceSize, faceSize ).ToArray(), Width, Height );
			Buffer.BlockCopy( decoded, 0, rgba, face * Width * Height * 4, decoded.Length );
		}
		return rgba;
	}
}
