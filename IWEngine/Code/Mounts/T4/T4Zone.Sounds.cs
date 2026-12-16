using IWEngine.Formats;

namespace IWEngine.T4;

sealed partial class T4Zone
{
	/// <summary>
	/// The sounds of a sound alias list: 0xB8 byte entries, each with the name of another alias that plays along with it at
	/// +12, a file at +20, its least and greatest volume, pitch and distance from +28, how likely it is at +60, its flags
	/// at +132 (the first is that it loops, the six from the 22nd the bus it is mixed on) and the curve it fades along at +136.
	/// </summary>
	public override List<SoundAliasData> ReadSoundAliases( uint list )
	{
		var sounds = new List<SoundAliasData>();
		uint aliases = U32( list + 4 );
		int count = I32( list + 8 );
		if ( count <= 0 || count > 256 || !IsValid( aliases, 0xB8 * count ) ) return sounds;

		for ( uint i = 0; i < count; i++ )
		{
			uint alias = aliases + i * 0xB8;
			if ( SoundAliasFile( alias ) is not { } file ) continue;
			sounds.Add( new SoundAliasData
			{
				File = file,
				MinVolume = F32( alias + 28 ),
				MaxVolume = F32( alias + 32 ),
				MinPitch = F32( alias + 36 ),
				MaxPitch = F32( alias + 40 ),
				MinDistance = F32( alias + 44 ),
				MaxDistance = F32( alias + 48 ),
				Probability = F32( alias + 60 ),
				Loops = (U32( alias + 132 ) & 1) != 0,
				Bus = (int)(U32( alias + 132 ) >> 22 & 63),
				Curve = I32( alias + 136 ),
				Secondary = String( U32( alias + 12 ) ) is { Length: > 0 } other ? other : null,
			} );
		}
		return sounds;
	}

	/// <summary>
	/// How the game mixes its sounds (SndDriverGlobals): 64 buses of 0x40 bytes from +0x1404, each with a name and at +32 how
	/// loud it is, then the curves sounds fade along, 0x64 bytes each from +0x2404: a name, at +32 how many points, and those.
	/// </summary>
	internal (float[] Buses, float[][] Curves)? ReadSoundMix()
	{
		foreach ( var (type, at) in Loaded )
		{
			if ( type != XAssetType.SndDriverGlobals || !IsValid( at, 0x5C04 ) ) continue;
			var buses = new float[64];
			for ( uint i = 0; i < buses.Length; i++ ) buses[i] = F32( at + 0x1404 + i * 0x40 + 32 );
			var curves = new float[32][];
			for ( uint i = 0; i < curves.Length; i++ )
			{
				uint curve = at + 0x2404 + i * 0x64;
				if ( U8( curve ) == 0 || I32( curve + 32 ) is not (>= 2 and <= 8 and var points) ) continue;
				curves[i] = new float[points * 2];
				for ( uint k = 0; k < points * 2; k++ ) curves[i][k] = F32( curve + 36 + k * 4 );
			}
			return (buses, curves);
		}
		return null;
	}

	public override List<string> ReadSoundAlias( uint list ) => [.. ReadSoundAliases( list ).Select( s => s.File )];

	/// <summary>An alias's file (20): whether it is one loaded with the zone, and that or a streamed file's directory and name.</summary>
	string SoundAliasFile( uint alias )
	{
		uint file = U32( alias + 20 );
		if ( !IsValid( file, 20 ) ) return null;
		string path;
		if ( U8( file ) == 1 ) path = NameOf( XAssetType.LoadedSound, U32( file + 4 ) );
		else
		{
			path = String( U32( file + 12 ) );
			if ( path is not null && String( U32( file + 8 ) ) is { Length: > 0 } folder ) path = folder + "/" + path;
		}
		return string.IsNullOrEmpty( path ) ? null : path.Replace( '\\', '/' );
	}

	/// <summary>A LoadedSound is a whole .wav file, most of them of four bits to a sample and about one in ten xWMA.</summary>
	public override SoundData ReadSound( uint sound )
	{
		if ( !IsValid( sound, 12 ) ) return null;
		int length = I32( sound + 8 );
		uint data = U32( sound + 4 );
		if ( length <= 0 || !IsValid( data, length ) ) return null;
		var file = Span( data, length ).ToArray();
		if ( Xwma.IsXwma( file ) )
			return Xwma.Decode( file, out int rate, out int channels ) is { Length: > 0 } samples ? new SoundData { Format = 1, Rate = rate, Bits = 16, Channels = channels, Samples = samples } : null;
		if ( Wav.Parse( file ) is not { } info ) return null;
		bool packed = info.Encoding == WavEncoding.MsAdpcm;
		if ( !packed && info.Encoding != WavEncoding.Pcm ) return null;
		return new SoundData
		{
			Format = 1,
			Rate = info.SampleRate,
			Bits = packed ? 16 : info.BitsPerSample,
			Channels = info.Channels,
			Samples = packed ? Adpcm.Unpack( file, info ) : file[info.DataOffset..(info.DataOffset + info.DataLength)],
		};
	}
}
