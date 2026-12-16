using System.Globalization;
using System.Text.RegularExpressions;
using Vec3 = System.Numerics.Vector3;

namespace IWEngine.Formats;

/// <summary>
/// What the games keep in text rather than in structures: their scripts and vision files. The script language and the
/// ways levels use it are the same from one game to the next.
/// </summary>
public static class Scripts
{
	/// <summary>
	/// What a level's scripts play all over it as it starts. A multiplayer level's script names its track; a campaign
	/// level's ambience script names several, sets one, and lists the sounds heard now and then with how likely each is.
	/// </summary>
	public static AmbienceData ReadAmbience( IEnumerable<string> scripts )
	{
		const RegexOptions Any = RegexOptions.IgnoreCase;
		var ambience = new AmbienceData();
		foreach ( var script in scripts )
		{
			var text = Regex.Replace( Regex.Replace( script ?? "", @"/\*.*?\*/", "", RegexOptions.Singleline ), @"//[^\n]*", "" );
			if ( Regex.Match( text, @"ambientPlay\s*\(\s*""(\w+)""", Any ) is { Success: true } play ) ambience.Track ??= play.Groups[1].Value;

			var tracks = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			foreach ( Match m in Regex.Matches( text, @"ambient_track\s*\[\s*""([^""]+)""\s*\]\s*=\s*""(\w+)""", Any ) ) tracks[m.Groups[1].Value] = m.Groups[2].Value;
			if ( tracks.Count == 0 ) continue;
			var set = Regex.Matches( text, @"set_ambient\s*\(\s*""([^""]+)""", Any ).Select( m => m.Groups[1].Value ).Where( tracks.ContainsKey );
			// one level begins inside a helicopter, which nobody who walks about it is in
			var names = set.Concat( tracks.Keys ).ToList();
			ambience.Track ??= tracks[names.FirstOrDefault( n => !n.Contains( "helicopter", StringComparison.OrdinalIgnoreCase ) ) ?? names[0]];

			var events = new Dictionary<string, List<(string, float)>>( StringComparer.OrdinalIgnoreCase );
			foreach ( Match m in Regex.Matches( text, @"ambientEvent\s*\(\s*""([^""]+)""\s*,\s*""(\w+)""\s*,\s*([\d.]+)", Any ) )
			{
				if ( !events.TryGetValue( m.Groups[1].Value, out var list ) ) events[m.Groups[1].Value] = list = [];
				list.Add( (m.Groups[2].Value, Number( m.Groups[3].Value )) );
			}
			if ( events.Count == 0 || ambience.Events.Count > 0 ) continue;
			var start = Regex.Matches( text, @"ambientEventStart\s*\(\s*""([^""]+)""", Any ).Select( m => m.Groups[1].Value ).FirstOrDefault( events.ContainsKey ) ?? events.Keys.First();
			if ( Regex.Match( text, $@"ambientDelay\s*\(\s*""{Regex.Escape( start )}""\s*,\s*([\d.]+)\s*,\s*([\d.]+)", Any ) is not { Success: true } delay ) continue;
			ambience.Events = events[start];
			(ambience.MinDelay, ambience.MaxDelay) = (Number( delay.Groups[1].Value ), Number( delay.Groups[2].Value ));
		}
		return ambience;

		static float Number( string s ) => float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : 0;
	}

	/// <summary>
	/// The settings of a vision file: lines of a setting and its value in quotes, up to the first comment block (the
	/// files keep old values commented out below).
	/// </summary>
	public static Dictionary<string, string> ReadVision( string text )
	{
		var values = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		if ( text is null ) return values;
		foreach ( var raw in text.Split( '\n' ) )
		{
			var line = raw.Trim();
			if ( line.StartsWith( "/*" ) ) break;
			if ( line.Length == 0 || line.StartsWith( "//" ) ) continue;
			int quote = line.IndexOf( '"' );
			if ( quote <= 0 ) continue;
			values[line[..quote].Trim()] = line[(quote + 1)..].TrimEnd( '"', ' ', '\t', '\r' );
		}
		return values;
	}

	internal static readonly Regex Comments = new( @"/\*.*?\*/|//[^\n]*", RegexOptions.Singleline );

	static readonly Regex FogStatements = new( @"(?<name>level\.[\w\.]+(\[\s*""\w+""\s*\])?)\s*=\s*(?<value>[^;=]+);|setExpFog\s*\((?<fog>[^;]*)\)\s*;", RegexOptions.IgnoreCase );

	/// <summary>The body of a script's main function: what runs when the level starts.</summary>
	internal static string MainOf( string script )
	{
		var main = Regex.Match( script, @"^\s*main\s*\(\s*\)\s*\{", RegexOptions.Multiline );
		if ( !main.Success ) return "";
		int start = main.Index + main.Length, depth = 1, at = start;
		for ( ; at < script.Length && depth > 0; at++ )
		{
			if ( script[at] == '{' ) depth++;
			else if ( script[at] == '}' ) depth--;
		}
		return script[start..at];
	}

	/// <summary>The last fog a piece of script sets: the start, how far past it half is hidden, and the colour.</summary>
	/// <param name="opacity">Whether the sixth number is the most it hides, as it is since Modern Warfare 2, and not a time.</param>
	internal static FogData FogIn( string script, bool opacity = false )
	{
		// cargoship gives its fog through variables it has just set
		var known = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );
		float? Value( string text )
		{
			float result = 0;
			var parts = text.Split( '/' );
			for ( int i = 0; i < parts.Length; i++ )
			{
				var part = parts[i].Trim();
				if ( !float.TryParse( part, NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) && !known.TryGetValue( part, out value ) ) return null;
				if ( i == 0 ) result = value;
				else if ( value != 0 ) result /= value;
				else return null;
			}
			return result;
		}

		FogData fog = null;
		foreach ( Match match in FogStatements.Matches( script ) )
		{
			if ( match.Groups["name"].Success )
			{
				if ( Value( match.Groups["value"].Value ) is { } value ) known[match.Groups["name"].Value] = value;
				continue;
			}
			var values = match.Groups["fog"].Value.Split( ',' ).Select( Value ).ToArray();
			if ( values.Length < 5 || values.Take( 5 ).Any( v => v is null ) || values[1] <= 0 ) continue;
			fog = new FogData { Start = values[0].Value, Halfway = values[1].Value, Color = [values[2].Value, values[3].Value, values[4].Value] };
			if ( opacity ) fog.MaxOpacity = Math.Clamp( values.ElementAtOrDefault( 5 ) ?? 1, 0, 1 );
		}
		return fog;
	}

	/// <summary>
	/// The effects the game's shared script (maps/mp/_global_fx.gsc) plays in any level: each of its global_FX calls names a
	/// target name and an effect, and the effect plays at every script_struct of the level with that target name. This is
	/// where the fire of a burning barrel and the haze of a lit street light come from: the level's own scripts hold neither.
	/// </summary>
	public static List<FxPlacement> ReadGlobalEffects( string script, string entities )
	{
		var placed = new List<FxPlacement>();
		if ( string.IsNullOrEmpty( script ) || string.IsNullOrEmpty( entities ) ) return placed;

		var effects = new Dictionary<string, (string Effect, string Sound)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var raw in script.Split( '\n' ) )
		{
			var line = raw.Trim();
			if ( line.StartsWith( "//" ) ) continue;
			var call = Regex.Match( line, "^global_FX\\s*\\(\\s*\"([^\"]+)\"\\s*,\\s*\"([^\"]+)\"\\s*,\\s*\"([^\"]+)\"(?:\\s*,[^,]*,\\s*\"([^\"]+)\")?", RegexOptions.IgnoreCase );
			if ( call.Success ) effects[call.Groups[1].Value] = (call.Groups[3].Value, call.Groups[4].Success ? call.Groups[4].Value : null);
		}
		if ( effects.Count == 0 ) return placed;

		static Vec3 Parse( string s )
		{
			var parts = (s ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
			float F( int i ) => i < parts.Length && float.TryParse( parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : 0;
			return new Vec3( F( 0 ), F( 1 ), F( 2 ) );
		}

		// entities are blocks of quoted key and value pairs in braces
		foreach ( Match block in Regex.Matches( entities, "\\{([^{}]*)\\}" ) )
		{
			var keys = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			foreach ( Match pair in Regex.Matches( block.Groups[1].Value, "\"([^\"]*)\"\\s+\"([^\"]*)\"" ) )
				keys[pair.Groups[1].Value] = pair.Groups[2].Value;
			if ( keys.GetValueOrDefault( "classname" ) != "script_struct" || !effects.TryGetValue( keys.GetValueOrDefault( "targetname" ) ?? "", out var effect ) ) continue;
			// the script starts them all 15 to 20 seconds back, so what loops in them is already under way
			placed.Add( new FxPlacement { Id = keys["targetname"], Effect = effect.Effect, Sound = effect.Sound, Origin = Parse( keys.GetValueOrDefault( "origin" ) ), Angles = Parse( keys.GetValueOrDefault( "angles" ) ), Delay = -15 } );
		}
		return placed;
	}

	// level._effect[ "id" ] = loadfx( "path" );
	internal static void ReadLoadFx( string text, Dictionary<string, string> ids )
	{
		var match = Regex.Matches( text, @"_effect\s*\[\s*""([^""]+)""\s*\]\s*=\s*loadfx\s*\(\s*""([^""]+)""", RegexOptions.IgnoreCase );
		foreach ( Match m in match ) ids[m.Groups[1].Value] = m.Groups[2].Value;
	}

	internal static void ReadCreateFx( string text, List<FxPlacement> placed, List<FxPlacement> exploders = null )
	{
		FxPlacement current = null;
		static Vec3 Parse( string s )
		{
			var parts = s.Split( ',' );
			if ( parts.Length < 3 ) return default;
			float F( string v ) => float.TryParse( v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : 0;
			return new Vec3( F( parts[0] ), F( parts[1] ), F( parts[2] ) );
		}

		foreach ( var raw in text.Split( '\n' ) )
		{
			var line = raw.Trim();
			if ( line.StartsWith( "//" ) ) continue;
			var create = Regex.Match( line, @"create(\w+)\s*\((?:\s*""([^""]+)"")?", RegexOptions.IgnoreCase );
			if ( create.Success )
			{
				// what else a script makes, such as an exploder, is not there as the level starts; its settings are its own
				var kind = create.Groups[1].Value.ToLowerInvariant();
				current = new FxPlacement { Id = create.Groups[2].Value, Loop = kind == "loopeffect" };
				if ( kind is "oneshoteffect" or "loopeffect" or "loopsound" ) placed.Add( current );
				else if ( kind is "exploder" ) exploders?.Add( current );
				continue;
			}
			if ( current is null ) continue;
			var field = Regex.Match( line, @"\.v\s*\[\s*""(\w+)""\s*\]\s*=\s*(.+?);" );
			if ( !field.Success ) continue;
			var value = field.Groups[2].Value.Trim();
			switch ( field.Groups[1].Value.ToLowerInvariant() )
			{
				case "origin": current.Origin = Parse( value.Trim( '(', ')', ' ' ) ); break;
				case "angles": current.Angles = Parse( value.Trim( '(', ')', ' ' ) ); break;
				case "soundalias": current.Sound = value.Trim( '"' ) is { Length: > 0 } alias && alias != "nil" ? alias : null; break;
				case "exploder": int.TryParse( value, out current.Exploder ); break;
				case "delay": float.TryParse( value, NumberStyles.Float, CultureInfo.InvariantCulture, out current.Delay ); break;
			}
		}
	}

	/// <summary>
	/// The destructibles the game's script declares, by the name levels give them. The script's makeType picks a function
	/// by that name and hands it the name or a colour; the function builds the type with calls that each add to the last
	/// thing made: a create starts the object, a part starts another part, a state adds a state to the last part, and the
	/// rest (effects, sounds, an explosion) belong to the last state.
	/// </summary>
	/// <param name="first">Whether the script is of Call of Duty 4's kind, whose calls take less than later ones.</param>
	public static Dictionary<string, DestructibleType> ReadDestructibleTypes( string script, bool first )
	{
		var types = new Dictionary<string, DestructibleType>( StringComparer.OrdinalIgnoreCase );
		if ( string.IsNullOrEmpty( script ) ) return types;

		// comments out, so what the script has switched off stays off
		script = Regex.Replace( script, @"/\*.*?\*/", "", RegexOptions.Singleline );
		script = Regex.Replace( script, @"//[^\n]*", "" );

		// functions: a name and parameters at the start of a line, then a body in braces
		var functions = new Dictionary<string, (string[] Parameters, string Body)>( StringComparer.OrdinalIgnoreCase );
		foreach ( Match m in Regex.Matches( script, @"^(\w+)\s*\(([^)]*)\)\s*\{", RegexOptions.Multiline ) )
		{
			int start = m.Index + m.Length, depth = 1, i = start;
			for ( ; i < script.Length && depth > 0; i++ )
			{
				if ( script[i] == '{' ) depth++;
				else if ( script[i] == '}' ) depth--;
			}
			var parameters = m.Groups[2].Value.Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries );
			functions[m.Groups[1].Value] = (parameters, script[start..Math.Max( start, i - 1 )]);
		}
		if ( !functions.TryGetValue( "makeType", out var make ) ) return types;

		// each case of makeType's switch names a type and calls the function that builds it
		foreach ( Match m in Regex.Matches( make.Body, "case\\s+\"([^\"]+)\"\\s*:\\s*(\\w+)\\s*\\(([^;]*)\\)\\s*;" ) )
		{
			var name = m.Groups[1].Value;
			if ( !functions.TryGetValue( m.Groups[2].Value, out var function ) ) continue;
			var variables = new Dictionary<string, object>( StringComparer.OrdinalIgnoreCase ) { ["destructibleType"] = name };
			var arguments = SplitArguments( m.Groups[3].Value );
			for ( int i = 0; i < function.Parameters.Length; i++ )
				variables[function.Parameters[i]] = i < arguments.Count ? Evaluate( arguments[i], variables ) : null;

			var type = BuildDestructible( function.Body, variables, first );
			if ( type is null || type.Parts.Count == 0 ) continue;
			type.Name = name;
			types[name] = type;
		}
		return types;
	}

	static DestructibleType BuildDestructible( string body, Dictionary<string, object> variables, bool first )
	{
		DestructibleType type = null;
		DestructibleState last = null;
		foreach ( Match statement in Regex.Matches( body, @"(\w+)\s*=\s*([^;]+);|(\w+)\s*\(([^;]*)\)\s*;" ) )
		{
			if ( statement.Groups[1].Success )
			{
				variables[statement.Groups[1].Value] = Evaluate( statement.Groups[2].Value, variables );
				continue;
			}

			var a = SplitArguments( statement.Groups[4].Value ).Select( x => Evaluate( x, variables ) ).ToList();
			string Text( int i ) => i < a.Count ? a[i] as string : null;
			float? Number( int i ) => i < a.Count && a[i] is float f ? f : null;

			switch ( statement.Groups[3].Value.ToLowerInvariant() )
			{
				case "destructible_create":
					// the later kind has the bone that stands for the whole object ahead of the rest
					int shift = first ? 0 : 1;
					type = new DestructibleType { BaseTag = first ? null : Text( 1 ), First = first };
					type.Parts.Add( [last = new DestructibleState { Health = Number( 1 + shift ), DamageCause = Text( 4 + shift ) }] );
					break;
				case "destructible_part" when type is not null:
					type.Parts.Add( [last = new DestructibleState { Tag = Text( 0 ), Model = Text( 1 ), Health = Number( 2 ), DamageCause = Text( 5 ), AlsoDamageParent = Number( 6 ), PhysicsOnExplosion = Number( 7 ), ReceiveFromParent = Number( 9 ) }] );
					break;
				case "destructible_state" when type is not null:
					type.Parts[^1].Add( last = new DestructibleState { Tag = Text( 0 ), Model = Text( 1 ), Health = Number( 2 ), DamageCause = Text( 5 ) } );
					break;
				case "destructible_splash_damage_scaler" when last is not null:
					last.SplashScale = Number( 0 );
					break;
				case "destructible_fx" when last is not null && Text( 1 ) is { } fx:
					if ( first ) last.Fx.Clear();
					// the game picks one of the groups a state's effects are in; the first stands for them all here
					if ( Number( 4 ) is not > 0 ) last.Fx.Add( (fx, Text( 0 ), a.Count < 3 || a[2] is not false, Text( 3 )?.ToLowerInvariant()) );
					break;
				case "destructible_loopfx" when last is not null && Text( 1 ) is { } loopFx:
					if ( first ) last.LoopFx.Clear();
					last.LoopFx.Add( (loopFx, Text( 0 ), Number( 2 ) ?? 1) );
					break;
				case "destructible_healthdrain" when last is not null:
					(last.DrainAmount, last.DrainInterval) = (Number( 0 ) ?? 0, Number( 1 ) ?? 1);
					break;
				case "destructible_sound" when last is not null && Text( 0 ) is { } sound:
					if ( Number( 2 ) is not > 0 ) last.Sounds.Add( (sound, Text( 1 )?.ToLowerInvariant()) );
					break;
				case "destructible_loopsound" when last is not null && Text( 0 ) is { } loop:
					last.LoopSounds.Add( (loop, Text( 1 )?.ToLowerInvariant()) );
					break;
				case "destructible_physics" when last is not null:
					last.Physics.Add( (Text( 0 ), a.Count > 1 ? a[1] as float[] : null) );
					break;
				case "destructible_explode" when last is not null:
					last.Explodes = true;
					(last.ForceMin, last.ForceMax, last.Range) = (Number( 0 ) ?? 0, Number( 1 ) ?? 0, Number( 2 ) ?? 0);
					// the later kind has a range for each game, the fourth being multiplayer's
					if ( first ) (last.MinDamage, last.MaxDamage) = (Number( 3 ) ?? 0, Number( 4 ) ?? 0);
					else (last.Range, last.MinDamage, last.MaxDamage) = (Number( 3 ) ?? last.Range, Number( 4 ) ?? 0, Number( 5 ) ?? 0);
					last.OriginOffset = Number( 7 ) ?? 80;
					break;
			}
		}
		return type;
	}

	/// <summary>Arguments apart at the commas that are outside quotes and brackets.</summary>
	static List<string> SplitArguments( string text )
	{
		var list = new List<string>();
		int depth = 0, start = 0;
		bool quoted = false;
		for ( int i = 0; i < text.Length; i++ )
		{
			char c = text[i];
			if ( c == '"' ) quoted = !quoted;
			else if ( quoted ) continue;
			else if ( c == '(' ) depth++;
			else if ( c == ')' ) depth--;
			else if ( c == ',' && depth == 0 ) { list.Add( text[start..i] ); start = i + 1; }
		}
		if ( text[start..].Trim().Length > 0 || list.Count > 0 ) list.Add( text[start..] );
		return list;
	}

	/// <summary>
	/// The value of one of the script's expressions: a string, a number, true or false, three numbers in brackets, a
	/// variable, or those joined with '+'. Anything else, such as an animation, is null.
	/// </summary>
	static object Evaluate( string expression, Dictionary<string, object> variables )
	{
		if ( Regex.Match( expression, @"^\s*\(\s*(-?[\d.]+)\s*,\s*(-?[\d.]+)\s*,\s*(-?[\d.]+)\s*\)\s*$" ) is { Success: true } vector )
			return new float[] { float.Parse( vector.Groups[1].Value, CultureInfo.InvariantCulture ), float.Parse( vector.Groups[2].Value, CultureInfo.InvariantCulture ), float.Parse( vector.Groups[3].Value, CultureInfo.InvariantCulture ) };

		object total = null;
		bool any = false;
		foreach ( var raw in Regex.Split( expression, "\\+(?=(?:[^\"]*\"[^\"]*\")*[^\"]*$)" ) )
		{
			var term = raw.Trim();
			object value = null;
			if ( term.Length >= 2 && term[0] == '"' && term[^1] == '"' ) value = term[1..^1];
			else if ( float.TryParse( term, NumberStyles.Float, CultureInfo.InvariantCulture, out float number ) ) value = number;
			else if ( term == "true" ) value = true;
			else if ( term == "false" ) value = false;
			else if ( variables.TryGetValue( term, out var variable ) ) value = variable;

			if ( !any ) total = value;
			else if ( total is float x && value is float y ) total = x + y;
			else total = Join( total ) + Join( value );
			any = true;
		}
		return total;

		static string Join( object value ) => value switch { string s => s, float f => f.ToString( CultureInfo.InvariantCulture ), _ => "" };
	}
}
