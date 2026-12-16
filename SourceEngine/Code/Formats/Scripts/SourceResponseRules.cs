using System;
using System.Globalization;
using System.Text.RegularExpressions;
using static Source1.ScriptTokens;

namespace Source1;

/// <summary>
/// Reads the talker response rules (scripts/talker/response_rules.txt and its includes) into concept -> rules. A rule keeps
/// its required criteria other than the concept, with enumerations resolved; weighted criteria only rank rules and are dropped.
/// Responses can name waves, sound scripts, or sentence groups. Single-sound scene summaries give the authored
/// sound script. Scenes without a summary can resolve a matching voice wave, including gender variants.
/// </summary>
internal static class SourceResponseRules
{
	internal sealed record Response( string Wave, string Sound, string Sentence, float Weight, string Scene = null );
	internal sealed record Rule( Dictionary<string, string> Criteria, Response[] Responses );

	sealed record Criterion( string Key, string Value, bool Required );
	sealed record Entry( string Type, string Value, float Weight );

	sealed class State
	{
		public readonly Dictionary<string, string> Enumerations = new( StringComparer.OrdinalIgnoreCase );
		public readonly Dictionary<string, Criterion> Criteria = new( StringComparer.OrdinalIgnoreCase );
		public readonly Dictionary<string, List<Entry>> Responses = new( StringComparer.OrdinalIgnoreCase );
		public readonly List<(List<Criterion> Criteria, List<string> Responses)> Rules = [];
		public readonly HashSet<string> Files = new( StringComparer.OrdinalIgnoreCase );
	}

	/// <summary>Parses <paramref name="path"/> and its includes; <paramref name="read"/> returns a script's text or null when it is missing.</summary>
	internal static Dictionary<string, List<Rule>> Parse( string path, Func<string, string> read, Func<string, bool> exists, SourceSceneSounds scenes, IEnumerable<string> otherManifests )
	{
		var state = new State();
		Read( state, path, read );
		// A combined installation can have episode manifests that omit base-game speakers.
		// Keep the selected rules and follow extra stock includes once, in content order.
		foreach ( var manifest in otherManifests )
		{
			var tokens = Tokenize( manifest );
			for ( var i = 0; i + 1 < tokens.Count; i++ )
				if ( tokens[i].Text.Equals( "#include", StringComparison.OrdinalIgnoreCase ) )
					ReadInclude( state, tokens[++i].Text, read );
		}

		var concepts = new Dictionary<string, List<Rule>>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (criteria, responses) in state.Rules )
		{
			var concept = criteria.FirstOrDefault( x => x.Key.Equals( "concept", StringComparison.OrdinalIgnoreCase ) )?.Value;
			if ( string.IsNullOrEmpty( concept ) )
				continue;

			var lines = responses.SelectMany( x => Flatten( state, x, 1, exists, scenes, 0 ) ).ToArray();
			if ( lines.Length == 0 )
				continue;

			var required = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var criterion in criteria.Where( x => x.Required && !x.Key.Equals( "concept", StringComparison.OrdinalIgnoreCase ) ) )
				required[criterion.Key.ToLowerInvariant()] = Regex.Replace( criterion.Value, "\\[([^\\]]+)\\]", m => state.Enumerations.GetValueOrDefault( m.Groups[1].Value, m.Value ) ).ToLowerInvariant();

			var key = concept.ToLowerInvariant();
			if ( !concepts.TryGetValue( key, out var rules ) )
				concepts[key] = rules = [];
			rules.Add( new Rule( required, lines ) );
		}

		return concepts;
	}

	static IEnumerable<Response> Flatten( State state, string group, float weight, Func<string, bool> exists, SourceSceneSounds scenes, int depth )
	{
		if ( depth > 8 || !state.Responses.TryGetValue( group, out var entries ) || entries.Count == 0 )
			yield break;

		var total = entries.Sum( x => x.Weight );
		foreach ( var entry in entries )
		{
			var share = total > 0 ? weight * entry.Weight / total : 0;
			switch ( entry.Type.ToLowerInvariant() )
			{
				case "response":
					foreach ( var nested in Flatten( state, entry.Value, share, exists, scenes, depth + 1 ) )
						yield return nested;
					break;
				case "scene":
					if ( scenes?.Find( entry.Value ) is { } sound )
						yield return Spoken( sound, share ) with { Scene = entry.Value };
					else if ( SceneWave( entry.Value, exists ) is { } wave )
						yield return new Response( wave, null, null, share, entry.Value );
					else if ( scenes?.Contains( entry.Value ) == true )
						yield return new Response( null, null, null, share, entry.Value );
					break;
				case "speak":
					yield return Spoken( entry.Value, share );
					break;
				case "sentence":
					yield return new Response( null, null, entry.Value.TrimStart( '!' ), share );
					break;
			}
		}
	}

	static Response Spoken( string name, float weight )
	{
		if ( !name.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase ) )
			return new Response( null, name, null, weight );

		var wave = name.TrimStart( '*', '#', '@', '>', '<', '^', ')', '}', '$', '?' ).Replace( '\\', '/' ).ToLowerInvariant();
		return new Response( wave.StartsWith( "sound/" ) ? wave : $"sound/{wave}", null, null, weight );
	}

	static string SceneWave( string scene, Func<string, bool> exists )
	{
		scene = scene.Replace( '\\', '/' ).ToLowerInvariant();
		if ( !scene.StartsWith( "scenes/", StringComparison.Ordinal ) || !scene.EndsWith( ".vcd", StringComparison.Ordinal ) )
			return null;

		var wave = $"sound/vo/{scene["scenes/".Length..^".vcd".Length]}.wav";
		var genders = wave.Contains( "$gender" ) ? new[] { wave.Replace( "$gender", "male" ), wave.Replace( "$gender", "female" ) } : [wave];
		return genders.Any( exists ) ? wave : null;
	}

	static void ReadInclude( State state, string include, Func<string, string> read ) =>
		Read( state, $"scripts/{include.Replace( '\\', '/' ).ToLowerInvariant()}", read );

	static void Read( State state, string path, Func<string, string> read )
	{
		if ( !state.Files.Add( path ) || read( path ) is not { } text )
			return;

		var tokens = Tokenize( text );
		var i = 0;
		while ( i < tokens.Count - 1 )
		{
			var keyword = tokens[i++];
			switch ( keyword.Text.ToLowerInvariant() )
			{
				case "#include":
					ReadInclude( state, tokens[i++].Text, read );
					break;
				case "enumeration":
					var enumeration = tokens[i++].Text;
					foreach ( var line in Block( tokens, ref i ) )
					{
						if ( line.Count >= 2 )
							state.Enumerations[$"{enumeration}::{line[0]}"] = line[1];
					}
					break;
				case "criterion":
					var criterion = Rest( tokens, ref i, keyword.Line );
					if ( criterion.Count >= 3 )
						state.Criteria[criterion[0]] = Inline( criterion.Skip( 1 ).ToList() );
					break;
				case "response":
					var name = tokens[i++].Text;
					var entries = new List<Entry>();
					if ( i < tokens.Count && tokens[i].Text == "{" )
					{
						foreach ( var line in Block( tokens, ref i ) )
						{
							if ( ResponseEntry( line ) is { } entry )
								entries.Add( entry );
						}
					}
					else if ( ResponseEntry( Rest( tokens, ref i, keyword.Line ) ) is { } entry )
					{
						entries.Add( entry );
					}
					state.Responses.TryAdd( name, entries );
					break;
				case "rule":
					i++;
					var criteria = new List<Criterion>();
					var responses = new List<string>();
					foreach ( var line in Block( tokens, ref i ) )
					{
						switch ( line[0].ToLowerInvariant() )
						{
							case "criteria":
							case "criterion":
								criteria.AddRange( line.Skip( 1 ).Select( x => state.Criteria.GetValueOrDefault( x ) ).Where( x => x is not null ) );
								break;
							case "response":
								responses.AddRange( line.Skip( 1 ) );
								break;
							case "matchonce":
							case "applycontext":
								break;
							default:
								if ( line.Count >= 2 )
									criteria.Add( Inline( line ) );
								break;
						}
					}
					state.Rules.Add( (criteria, responses) );
					break;
			}
		}
	}

	static Entry ResponseEntry( List<string> line )
	{
		if ( line.Count < 2 )
			return null;

		var weight = 1f;
		for ( var j = 2; j < line.Count - 1; j++ )
		{
			if ( line[j].Equals( "weight", StringComparison.OrdinalIgnoreCase ) && float.TryParse( line[j + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) )
				weight = value;
		}

		return new Entry( line[0], line[1], weight );
	}

	static Criterion Inline( List<string> line ) => new( line[0], line[1], line.Skip( 2 ).Any( x => x.Equals( "required", StringComparison.OrdinalIgnoreCase ) ) );
}
