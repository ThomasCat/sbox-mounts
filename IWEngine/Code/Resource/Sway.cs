using IWEngine.Formats;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace IWEngine;

/// <summary>What a model does while it stands in the wind, by the game's scripts.</summary>
sealed class SwayData
{
	/// <summary>The animations it has, one of which it is given: in the campaign's levels, and in multiplayer's.</summary>
	public List<string> Campaign = [], Multiplayer = [];
	/// <summary>The animation of it standing still, which the campaign mixes evenly into its own, or null.</summary>
	public string Still;
}

/// <summary>
/// The trees, bushes, washing and roof fans that move: the ones a level places as an "animated_model", which play a looping
/// animation by their model's name. The rest of a level's plants stand still in the games too.
/// </summary>
public abstract partial class IWGameMount
{
	readonly ConcurrentDictionary<string, SwayData> _sways = new( StringComparer.OrdinalIgnoreCase );

	internal SwayData Sway( string model ) => _sways.GetValueOrDefault( model );

	/// <summary>Takes down which animations go with which models from the scripts that say so. Called for several zones at once.</summary>
	void NoteSway( Zone zone, string name )
	{
		if ( name is null || !name.EndsWith( ".gsc", StringComparison.OrdinalIgnoreCase ) ) return;
		// one script for each model in the later game, and in the earlier one a part of the level's own
		if ( !name.Contains( "animated_models/", StringComparison.OrdinalIgnoreCase ) && !name.EndsWith( "_anim.gsc", StringComparison.OrdinalIgnoreCase ) ) return;
		if ( zone.ReadRawFile( name ) is not { Length: > 0 } text || !text.Contains( "anim_prop_models" ) ) return;

		var model = Regex.Match( text, @"^\s*model\s*=\s*""([^""]+)""", RegexOptions.Multiline ).Groups[1].Value;
		var found = new Dictionary<string, SwayData>( StringComparer.OrdinalIgnoreCase );
		foreach ( Match m in Regex.Matches( text, @"^\s*level\.anim_prop_models\[\s*(?:""([^""]+)""|model)\s*\]\[\s*""([^""]+)""\s*\]\s*=\s*(?:%\s*(\w+)|""([^""]+)"")", RegexOptions.Multiline ) )
		{
			var key = m.Groups[1].Success ? m.Groups[1].Value : model;
			if ( key.Length == 0 ) continue;
			if ( !found.TryGetValue( key, out var data ) ) found[key] = data = new();
			// the campaign's are given as animations, and multiplayer's by name
			bool campaign = m.Groups[3].Success;
			var anim = m.Groups[campaign ? 3 : 4].Value;
			if ( campaign && m.Groups[2].Value == "still" ) data.Still = anim;
			else (campaign ? data.Campaign : data.Multiplayer).Add( anim );
		}
		foreach ( var (key, data) in found ) _sways.TryAdd( key, data );
	}
}

/// <summary>One of those in a level: starts it somewhere along its animation, so that no two move together.</summary>
[Hide]
public sealed class IWSway : Component
{
	protected override void OnStart()
	{
		if ( GetComponent<SkinnedModelRenderer>() is { SceneModel: not null } renderer ) renderer.Sequence.TimeNormalized = Game.Random.Float( 0, 1 );
	}
}
