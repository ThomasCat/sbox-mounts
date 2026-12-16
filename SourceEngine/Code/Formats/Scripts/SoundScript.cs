using System;
using System.Globalization;

namespace Source1;

internal enum WaveEncoding { Standard, DistanceVariant, Directional, Doppler }

internal sealed record SourceSoundDefinition( string Name, string SourcePath, IReadOnlyList<string> Waves,
	(float Min, float Max) Volume, (float Min, float Max) Pitch, float SoundLevel, bool Dry, WaveEncoding Encoding = WaveEncoding.Standard )
{
	internal string Channel { get; init; }
	internal float CompatibilityAttenuation { get; init; }

	internal SourceSoundDefinition ForGender( string gender ) =>
		Waves.Any( w => w.Contains( "$gender" ) )
			? this with { Waves = Waves.Select( w => w.Replace( "$gender", gender ) ).ToArray() }
			: this;

	internal float Gain( float distance )
	{
		if ( SoundLevel == 0 ) return 1;
		if ( CompatibilityAttenuation > 0 ) return Math.Clamp( 1 - distance * CompatibilityAttenuation / 1000, 0, 1 );
		var relative = distance * MathF.Pow( 10, (60 - SoundLevel + 4 * distance / 1200) / 20 ) / 36;
		var gain = relative > 0.1f ? 1 / relative : 10;
		if ( gain > 0.5f )
		{
			var power = SoundLevel > 90 ? 2.5f + (SoundLevel - 90) * (0.8f - 2.5f) / 50 : 2.5f;
			gain = 1 - 0.5f * MathF.Pow( 0.5f / gain, power );
		}
		if ( gain < 0.01f )
			gain = Math.Max( 0.001f, 0.01f * (2 - relative * 0.01f) );
		return Math.Clamp( gain, 0, 1 );
	}

	internal float AudibleDistance()
	{
		if ( SoundLevel == 0 ) return 0;
		if ( CompatibilityAttenuation > 0 ) return 1000 / CompatibilityAttenuation;
		float max = 128;
		while ( Gain( max ) > 0.001f ) max *= 2;
		float min = 0;
		for ( int i = 0; i < 24; i++ )
		{
			var middle = (min + max) * 0.5f;
			if ( Gain( middle ) > 0.001f ) min = middle;
			else max = middle;
		}
		return max;
	}

	internal (float Time, float Value)[] SampleFalloff( float distance )
	{
		if ( SoundLevel == 0 ) return [(0, 1), (1, 1)];
		if ( CompatibilityAttenuation > 0 ) return [(0, 1), (1, Gain( distance ))];

		var frames = new (float Time, float Value)[257];
		for ( int i = 0; i < frames.Length; i++ )
		{
			var time = MathF.Pow( i / (float)(frames.Length - 1), 3 );
			frames[i] = (time, Gain( time * distance ));
		}
		return frames;
	}

	internal static SourceSoundDefinition Parse( VmtNode root, string path )
	{
		var parameters = new VmtParameters( root.Values, $"{path}: {root.Name}" );
		var waves = new List<string>();
		bool dry = false;
		var encoding = WaveEncoding.Standard;
		foreach ( var entry in root.Children )
		{
			if ( !entry.IsBlock && entry.Name.Equals( "wave", StringComparison.OrdinalIgnoreCase ) )
				AddWave( entry.Value );
			else if ( entry.IsBlock && entry.Name.Equals( "rndwave", StringComparison.OrdinalIgnoreCase ) )
			{
				foreach ( var wave in entry.Children )
				{
					if ( wave.IsBlock )
						throw new InvalidDataException( $"{path}: sound '{root.Name}' has an invalid random wave." );
					AddWave( wave.Value );
				}
			}
		}
		if ( waves.Count == 0 )
			throw new InvalidDataException( $"{path}: sound '{root.Name}' has no waves." );

		var volume = Range( parameters.String( "volume", "1" ), path );
		var pitch = Range( parameters.String( "pitch", "100" ), path );
		if ( volume.Min < 0 || pitch.Min <= 0 )
			throw new InvalidDataException( $"{path}: sound '{root.Name}' has invalid volume or pitch." );

		float level = 75;
		float compatibilityAttenuation = 0;
		foreach ( var entry in root.Children )
		{
			if ( entry.IsBlock ) continue;
			if ( entry.Name.Equals( "soundlevel", StringComparison.OrdinalIgnoreCase ) )
			{
				var range = Range( entry.Value, path );
				if ( range.Min != range.Max )
					throw new NotSupportedException( $"{path}: sound '{root.Name}' uses randomized sound levels." );
				level = range.Min;
				compatibilityAttenuation = 0;
			}
			else if ( entry.Name.Equals( "attenuation", StringComparison.OrdinalIgnoreCase )
				|| entry.Name.Equals( "CompatibilityAttenuation", StringComparison.OrdinalIgnoreCase ) )
			{
				var range = Range( entry.Value, path );
				if ( range.Min != range.Max || range.Min < 0 )
					throw new NotSupportedException( $"{path}: sound '{root.Name}' uses unsupported attenuation '{entry.Value}'." );
				// Compatibility events use GoldSrc's linear falloff, but mixer rules still use sound level.
				compatibilityAttenuation = entry.Name.Equals( "CompatibilityAttenuation", StringComparison.OrdinalIgnoreCase ) ? range.Min : 0;
				level = range.Min == 0 ? 0 : 50 + 20 / range.Min;
			}
		}
		if ( level < 0 || level > 255 || !float.IsFinite( level ) )
			throw new InvalidDataException( $"{path}: sound '{root.Name}' has invalid sound level." );
		level = MathF.Truncate( level );

		return new( root.Name, path, waves.AsReadOnly(), volume, (pitch.Min / 100, pitch.Max / 100), level, dry, encoding )
		{
			Channel = parameters.String( "channel" ),
			CompatibilityAttenuation = compatibilityAttenuation
		};

		void AddWave( string wave )
		{
			int prefix = 0;
			bool waveDry = false;
			var waveEncoding = WaveEncoding.Standard;
			// CS:GO and Jabroni supply additional playback prefixes on weapon waves.
			while ( prefix < wave.Length && "*?!#><^@)}(~`".Contains( wave[prefix] ) )
			{
				if ( "?!(".Contains( wave[prefix] ) )
					throw new NotSupportedException( $"{path}: sound '{root.Name}' uses unsupported wave encoding '{wave}'." );
				var mode = wave[prefix] switch
				{
					'^' => WaveEncoding.DistanceVariant,
					'<' => WaveEncoding.Directional,
					'>' => WaveEncoding.Doppler,
					_ => WaveEncoding.Standard
				};
				if ( mode != WaveEncoding.Standard )
				{
					if ( waveEncoding != WaveEncoding.Standard && waveEncoding != mode )
						throw new NotSupportedException( $"{path}: sound '{root.Name}' combines incompatible stereo channel encodings." );
					waveEncoding = mode;
				}
				waveDry |= wave[prefix++] == '#';
			}
			if ( waves.Count > 0 && dry != waveDry )
				throw new NotSupportedException( $"{path}: sound '{root.Name}' mixes dry and reverberated random waves." );
			dry = waveDry;
			if ( waves.Count > 0 && encoding != waveEncoding )
				throw new NotSupportedException( $"{path}: sound '{root.Name}' mixes wave encodings." );
			encoding = waveEncoding;
			wave = ScriptManifest.ContentPath( wave[prefix..] );
			if ( wave.Replace( "$gender", "" ).Contains( '$' ) || (!wave.EndsWith( ".wav" ) && !wave.EndsWith( ".mp3" ) && !wave.EndsWith( ".ogg" )) )
				throw new NotSupportedException( $"{path}: sound '{root.Name}' uses unsupported wave '{wave}'." );
			waves.Add( wave.StartsWith( "sound/" ) ? wave : $"sound/{wave}" );
		}
	}

	/// <summary>EmitSound also accepts a wave filename instead of a script event.</summary>
	internal static SourceSoundDefinition FromWave( string wave, string path ) =>
		Parse( new VmtNode( wave, null, [new VmtNode( "wave", wave, null )] ), path );

	internal static (float Min, float Max) Range( string text, string path )
	{
		var parts = text.Split( ',' );
		if ( parts.Length is < 1 or > 2 )
			throw new InvalidDataException( $"{path}: invalid sound range '{text}'." );
		var min = Value( parts[0].Trim() );
		var max = parts.Length == 1 ? min : Value( parts[1].Trim() );
		// Source samples between the two endpoints even when the script lists the higher one first.
		return (MathF.Min( min, max ), MathF.Max( min, max ));

		float Value( string value )
		{
			var constant = value.ToUpperInvariant() switch
			{
				"VOL_NORM" => 1.0f,
				"PITCH_NORM" => 100,
				"PITCH_LOW" => 95,
				"PITCH_HIGH" => 120,
				"SNDLVL_NONE" or "ATTN_NONE" => 0,
				"SNDLVL_IDLE" => 60,
				"SNDLVL_TALKING" => 80,
				"SNDLVL_NORM" => 75,
				"SNDLVL_STATIC" => 66,
				"SNDLVL_GUNFIRE" => 140,
				"ATTN_NORM" => 0.8f,
				"ATTN_IDLE" => 2.0f,
				"ATTN_STATIC" => 1.25f,
				"ATTN_RICOCHET" => 1.5f,
				"ATTN_GUNFIRE" => 0.27f,
				_ => float.NaN
			};
			if ( float.IsFinite( constant ) ) return constant;
			if ( value.StartsWith( "SNDLVL_", StringComparison.OrdinalIgnoreCase ) )
			{
				// Source reads the leading number and falls back to SNDLVL_NORM.
				var digits = value[7..].TakeWhile( char.IsAsciiDigit ).Count();
				return int.TryParse( value.AsSpan( 7, digits ), CultureInfo.InvariantCulture, out var level ) && level is > 0 and <= 180 ? level : 75;
			}
			if ( !float.TryParse( value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result ) || !float.IsFinite( result ) )
				throw new InvalidDataException( $"{path}: invalid sound value '{value}'." );
			return result;
		}
	}
}
