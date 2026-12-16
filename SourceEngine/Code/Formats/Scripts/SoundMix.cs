using System;
using System.Globalization;
using static Source1.ScriptTokens;

namespace Source1;

/// <summary>Static group gains from scripts/soundmixers.txt, in the game's rule order.</summary>
internal sealed class SoundMix
{
	readonly record struct Rule( string Path, string Channel, float MinLevel, float MaxLevel, float Gain );
	readonly List<Rule> rules = [];

	internal SoundMix( string text )
	{
		var tokens = Tokenize( text );
		var groups = ReadBlock( "GroupRules", "MixGroups" );
		var gains = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );
		foreach ( var row in ReadBlock( "Default_Mix" ) )
		{
			// Later games append sound effect and DSP columns after the volume.
			if ( row.Count >= 2 && Number( row[1], out var gain ) && gain >= 0 )
				gains[row[0]] = gain;
		}

		foreach ( var row in groups )
		{
			// Shared events have no emitter class or local player at import time.
			if ( row.Count < 6 || row[2].Length > 0 || !gains.TryGetValue( row[0], out var gain ) ) continue;
			float min = 0, max = float.MaxValue;
			if ( row[4].Length > 0 && !Number( row[4], out min ) ) continue;
			if ( row[5].Length > 0 && !Number( row[5], out max ) ) continue;
			rules.Add( new( row[1].Replace( '\\', '/' ), row[3], min, max, gain ) );
		}

		List<List<string>> ReadBlock( string name, string alias = null )
		{
			for ( int i = 1; i < tokens.Count; i++ )
			{
				if ( tokens[i].Text != "{" ) continue;
				var key = tokens[i - 1].Text;
				if ( key.Equals( name, StringComparison.OrdinalIgnoreCase ) || key.Equals( alias, StringComparison.OrdinalIgnoreCase ) )
					return Block( tokens, ref i );
			}
			return [];
		}
	}

	static bool Number( string text, out float value ) =>
		float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out value ) && float.IsFinite( value );

	internal float Gain( IReadOnlyList<string> waves, float level, string channel )
	{
		foreach ( var rule in rules )
		{
			if ( level < rule.MinLevel || level > rule.MaxLevel ) continue;
			if ( rule.Channel.Length > 0 && !rule.Channel.Equals( channel, StringComparison.OrdinalIgnoreCase ) ) continue;
			// A SoundEvent has one volume range for all its random waves.
			if ( rule.Path.Length == 0 || Matches( waves, rule.Path ) ) return rule.Gain;
		}
		return 1;
	}

	static bool Matches( IReadOnlyList<string> waves, string path )
	{
		for ( int i = 0; i < waves.Count; i++ )
			if ( !waves[i].Contains( path, StringComparison.OrdinalIgnoreCase ) ) return false;
		return true;
	}
}
