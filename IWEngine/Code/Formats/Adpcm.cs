using System.Buffers.Binary;

namespace IWEngine.Formats;

/// <summary>
/// Microsoft's ADPCM, as .wav files hold it: blocks that each begin with a predictor, a step and two samples for every
/// channel, and then have four bits for each sample after, the difference from what the two before it lead one to expect.
/// </summary>
public static class Adpcm
{
	static readonly int[] Adapt = [230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230];

	/// <summary>The file's samples as 16 bit ones.</summary>
	public static byte[] Unpack( byte[] file, WavInfo info )
	{
		int channels = info.Channels, header = 7 * channels;
		if ( channels is < 1 or > 2 || info.BlockAlign <= header || info.Coef1 is not { Length: > 0 } ) return [];

		var output = new List<short>( info.DataLength * 2 );
		Span<int> first = stackalloc int[2], second = stackalloc int[2], step = stackalloc int[2], c1 = stackalloc int[2], c2 = stackalloc int[2];
		for ( int at = info.DataOffset; at + header <= info.DataOffset + info.DataLength; at += info.BlockAlign )
		{
			var block = file.AsSpan( at, Math.Min( info.BlockAlign, info.DataOffset + info.DataLength - at ) );
			int Short( ReadOnlySpan<byte> b, int o ) => BinaryPrimitives.ReadInt16LittleEndian( b[o..] );
			for ( int c = 0; c < channels; c++ )
			{
				int predictor = Math.Min( (int)block[c], info.Coef1.Length - 1 );
				c1[c] = info.Coef1[predictor];
				c2[c] = info.Coef2[predictor];
				step[c] = Short( block, channels + c * 2 );
				first[c] = Short( block, channels * 3 + c * 2 );
				second[c] = Short( block, channels * 5 + c * 2 );
			}
			for ( int c = 0; c < channels; c++ ) output.Add( (short)second[c] );
			for ( int c = 0; c < channels; c++ ) output.Add( (short)first[c] );

			int channel = 0;
			for ( int i = header; i < block.Length; i++ )
			{
				for ( int half = 4; half >= 0; half -= 4 )
				{
					int bits = (block[i] >> half) & 0xF, difference = bits >= 8 ? bits - 16 : bits;
					int sample = Math.Clamp( ((first[channel] * c1[channel] + second[channel] * c2[channel]) >> 8) + difference * step[channel], short.MinValue, short.MaxValue );
					output.Add( (short)sample );
					second[channel] = first[channel];
					first[channel] = sample;
					step[channel] = Math.Max( 16, Adapt[bits] * step[channel] >> 8 );
					channel = channels - 1 - channel;
				}
			}
		}

		var bytes = new byte[output.Count * 2];
		for ( int i = 0; i < output.Count; i++ ) BinaryPrimitives.WriteInt16LittleEndian( bytes.AsSpan( i * 2 ), output[i] );
		return bytes;
	}
}
