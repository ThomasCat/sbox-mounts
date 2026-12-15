namespace IWEngine.Formats;

public enum PixelFormat { Rgba8, Dxt1, Dxt3, Dxt5 }

/// <summary>
/// A decoded image. For <see cref="PixelFormat.Rgba8"/> only the top mip is stored.
/// Compressed images keep their mip chain, largest first.
/// </summary>
public sealed class ImageData
{
	public int Width, Height;
	public PixelFormat Format = PixelFormat.Rgba8;
	public List<byte[]> Mips = new();
	public bool HasAlpha;

	public byte[] Pixels => Mips.Count > 0 ? Mips[0] : null;

	public static int MipSize( PixelFormat f, int w, int h )
	{
		w = Math.Max( 1, w ); h = Math.Max( 1, h );
		return f switch
		{
			PixelFormat.Rgba8 => w * h * 4,
			PixelFormat.Dxt1 => Math.Max( 1, (w + 3) / 4 ) * Math.Max( 1, (h + 3) / 4 ) * 8,
			_ => Math.Max( 1, (w + 3) / 4 ) * Math.Max( 1, (h + 3) / 4 ) * 16,
		};
	}

	/// <summary>Full chain down to 1x1 present?</summary>
	public bool HasFullMipChain
	{
		get
		{
			int levels = 1, w = Width, h = Height;
			while ( w > 1 || h > 1 ) { w = Math.Max( 1, w / 2 ); h = Math.Max( 1, h / 2 ); levels++; }
			return Mips.Count >= levels;
		}
	}

	/// <summary>Convert to RGBA8 (top mip only).</summary>
	public ImageData ToRgba()
	{
		if ( Format == PixelFormat.Rgba8 ) return this;
		var rgba = Dxt.Decode( Format, Mips[0], Width, Height );
		return new ImageData { Width = Width, Height = Height, Format = PixelFormat.Rgba8, Mips = { rgba }, HasAlpha = HasAlpha };
	}

	public static bool DetectAlpha( byte[] rgba )
	{
		for ( int i = 3; i < rgba.Length; i += 4 )
			if ( rgba[i] != 255 ) return true;
		return false;
	}
}

public static class Dxt
{
	public static byte[] Decode( PixelFormat format, byte[] blocks, int width, int height )
	{
		var outp = new byte[width * height * 4];
		int bw = Math.Max( 1, (width + 3) / 4 ), bh = Math.Max( 1, (height + 3) / 4 );
		int blockSize = format == PixelFormat.Dxt1 ? 8 : 16;
		var colors = new byte[16];
		var alpha = new byte[16];
		var pr = new int[4]; var pg = new int[4]; var pb = new int[4]; var pa = new int[4];

		for ( int by = 0; by < bh; by++ )
			for ( int bx = 0; bx < bw; bx++ )
			{
				int o = (by * bw + bx) * blockSize;
				if ( o + blockSize > blocks.Length ) return outp;

				int colorOffset = o;
				if ( format == PixelFormat.Dxt3 )
				{
					for ( int i = 0; i < 16; i++ )
					{
						int v = (blocks[o + i / 2] >> ((i & 1) * 4)) & 0xf;
						alpha[i] = (byte)(v * 17);
					}
					colorOffset = o + 8;
				}
				else if ( format == PixelFormat.Dxt5 )
				{
					int a0 = blocks[o], a1 = blocks[o + 1];
					ulong bits = 0;
					for ( int i = 0; i < 6; i++ ) bits |= (ulong)blocks[o + 2 + i] << (8 * i);
					for ( int i = 0; i < 16; i++ )
					{
						int code = (int)((bits >> (3 * i)) & 7);
						int a;
						if ( code == 0 ) a = a0;
						else if ( code == 1 ) a = a1;
						else if ( a0 > a1 ) a = ((8 - code) * a0 + (code - 1) * a1) / 7;
						else if ( code == 6 ) a = 0;
						else if ( code == 7 ) a = 255;
						else a = ((6 - code) * a0 + (code - 1) * a1) / 5;
						alpha[i] = (byte)a;
					}
					colorOffset = o + 8;
				}

				int c0 = blocks[colorOffset] | (blocks[colorOffset + 1] << 8);
				int c1 = blocks[colorOffset + 2] | (blocks[colorOffset + 3] << 8);
				Unpack565( c0, out pr[0], out pg[0], out pb[0] );
				Unpack565( c1, out pr[1], out pg[1], out pb[1] );
				pa[0] = pa[1] = pa[2] = pa[3] = 255;
				if ( c0 > c1 || format != PixelFormat.Dxt1 )
				{
					pr[2] = (2 * pr[0] + pr[1]) / 3; pg[2] = (2 * pg[0] + pg[1]) / 3; pb[2] = (2 * pb[0] + pb[1]) / 3;
					pr[3] = (pr[0] + 2 * pr[1]) / 3; pg[3] = (pg[0] + 2 * pg[1]) / 3; pb[3] = (pb[0] + 2 * pb[1]) / 3;
				}
				else
				{
					pr[2] = (pr[0] + pr[1]) / 2; pg[2] = (pg[0] + pg[1]) / 2; pb[2] = (pb[0] + pb[1]) / 2;
					pr[3] = pg[3] = pb[3] = 0; pa[3] = 0;
				}

				uint idx = (uint)(blocks[colorOffset + 4] | (blocks[colorOffset + 5] << 8) | (blocks[colorOffset + 6] << 16) | (blocks[colorOffset + 7] << 24));
				for ( int i = 0; i < 16; i++ )
				{
					int x = bx * 4 + (i & 3), y = by * 4 + (i >> 2);
					if ( x >= width || y >= height ) continue;
					int c = (int)((idx >> (2 * i)) & 3);
					int d = (y * width + x) * 4;
					outp[d] = (byte)pr[c]; outp[d + 1] = (byte)pg[c]; outp[d + 2] = (byte)pb[c];
					outp[d + 3] = format == PixelFormat.Dxt1 ? (byte)pa[c] : alpha[i];
				}
			}
		return outp;
	}

	static void Unpack565( int c, out int r, out int g, out int b )
	{
		r = ((c >> 11) & 31) * 255 / 31;
		g = ((c >> 5) & 63) * 255 / 63;
		b = (c & 31) * 255 / 31;
	}
}
