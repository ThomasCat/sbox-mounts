using System.Globalization;
using System.Text.RegularExpressions;

namespace IW4.Formats;

/// <summary>How a loose object moves: the game's physics preset.</summary>
public sealed class PhysPresetData
{
	public string Name;
	public float Mass, Bounce, Friction;
	/// <summary>How hard shots and blasts push it.</summary>
	public float BulletForce, ExplosiveForce;
	/// <summary>The start of the names of the sounds it makes when it hits something.</summary>
	public string SoundPrefix;
}

/// <summary>
/// An object a level leaves loose: clutter that physics moves once something disturbs it, or something that breaks.
/// </summary>
public sealed class DynEntData
{
	/// <summary>Whether it breaks when its health is gone, rather than only being knocked about.</summary>
	public bool Breaks;
	public float[] Origin = new float[3];
	/// <summary>x, y, z, w.</summary>
	public float[] Rotation = [0, 0, 0, 1];
	public string Model;
	/// <summary>The effect played where it breaks.</summary>
	public string DestroyFx;
	/// <summary>What it breaks into: models, with where each lies from the object's origin.</summary>
	public List<(string Model, float[] Offset)> Pieces = [];
	/// <summary>The preset's name, with the ',' kept off, and its values where the level's zone holds them.</summary>
	public string PresetName;
	public PhysPresetData Preset;
	public int Health;
}

/// <summary>One state of a destructible's part: what it looks like, and what happens when its health is gone.</summary>
public sealed class DestructibleState
{
	public string Tag, Model;
	public float? Health;
	/// <summary>"no_melee" when blows do it no harm.</summary>
	public string DamageCause;
	/// <summary>The share of a hit on this part that the whole object takes as well.</summary>
	public float? AlsoDamageParent;
	/// <summary>How hard the object's explosion throws this part, as a scale of the explosion's force; none leaves it on.</summary>
	public float? PhysicsOnExplosion;
	/// <summary>The share of a hit on the whole object that this part takes as well.</summary>
	public float? ReceiveFromParent;
	/// <summary>How much more a blast does it than it would a person, where the object sets that itself.</summary>
	public float? SplashScale;
	/// <summary>Effects, each with the bone it plays at, whether it turns with the bone, and the kind of damage it is for.</summary>
	public List<(string Name, string Tag, bool UseTagAngles, string Cause)> Fx = [];
	/// <summary>Effects played again and again, each with its bone and the seconds between.</summary>
	public List<(string Name, string Tag, float Rate)> LoopFx = [];
	public float DrainAmount, DrainInterval;
	/// <summary>Sound aliases, each with the kind of damage it plays for, or null for any.</summary>
	public List<(string Alias, string Cause)> Sounds = [], LoopSounds = [];
	/// <summary>
	/// The parts that come off as loose objects, by their bones, each with the speed it leaves at along the bone's axes. No
	/// bone is the part itself, and no speed is away from whoever hit it.
	/// </summary>
	public List<(string Tag, float[] Velocity)> Physics = [];
	public bool Explodes;
	public float ForceMin, ForceMax, Range, MinDamage, MaxDamage, OriginOffset = 80;
}

/// <summary>
/// A destructible as the game's script declares it: parts, the first being the object itself, each a run of states. The
/// object is one model with its parts as bones; which model it starts as is for the level to say.
/// </summary>
public sealed class DestructibleType
{
	public string Name;
	/// <summary>The bone that is the object itself: a hit on it is one on the whole, and not on a part.</summary>
	public string BaseTag;
	public List<List<DestructibleState>> Parts = [];
}

public static partial class ZoneReader
{
	/// <summary>PhysPreset (0x38): name, type, then mass, bounce, friction and the two force scales from +0xC, and the sound prefix at +0x20.</summary>
	public static PhysPresetData ReadPhysPreset( Zone zone, uint preset )
	{
		if ( !zone.IsValid( preset, 0x38 ) ) return null;
		var name = zone.String( zone.U32( preset ) );
		// a name with a ',' in front stands for a preset another zone holds
		if ( string.IsNullOrEmpty( name ) || name[0] == ',' ) return null;
		return new PhysPresetData
		{
			Name = name,
			Mass = zone.F32( preset + 0xC ),
			Bounce = zone.F32( preset + 0x10 ),
			Friction = zone.F32( preset + 0x14 ),
			BulletForce = zone.F32( preset + 0x18 ),
			ExplosiveForce = zone.F32( preset + 0x1C ),
			SoundPrefix = zone.String( zone.U32( preset + 0x20 ) ),
		};
	}

	/// <summary>The preset a model names at +0x188, or null.</summary>
	public static string ModelPresetName( Zone zone, uint model )
	{
		uint preset = zone.U32( model + 0x188 );
		return zone.IsValid( preset, 4 ) ? zone.String( zone.U32( preset ) )?.TrimStart( ',' ) : null;
	}

	/// <summary>
	/// The loose objects of a collision map: two lists of DynEntityDef (0x70) at +0x150 and +0x158, counted at +0x148 and
	/// +0x14A. Each holds its kind (1 clutter, 2 breakable), a rotation and origin, its model at +0x20, the effect it breaks
	/// with at +0x30, its physics preset at +0x38 and its health at +0x40. Those made of brushes rather than a model are
	/// left out.
	/// </summary>
	public static List<DynEntData> ReadDynEnts( Zone zone, uint clipMap )
	{
		var result = new List<DynEntData>();
		for ( uint list = 0; list < 2; list++ )
		{
			int count = zone.U16( clipMap + 0x148 + list * 2 );
			uint defs = zone.U32( clipMap + 0x150 + list * 8 );
			if ( count <= 0 || !zone.IsValid( defs, 0x70 * count ) ) continue;
			for ( uint i = 0; i < count; i++ )
			{
				uint def = defs + i * 0x70;
				int kind = zone.I32( def );
				var model = NameOf( zone, XAssetType.XModel, zone.U32( def + 0x20 ) );
				if ( kind is not (1 or 2) || string.IsNullOrEmpty( model ) ) continue;

				var ent = new DynEntData { Breaks = kind == 2, Model = model, Health = zone.I32( def + 0x40 ) };
				for ( uint k = 0; k < 4; k++ ) ent.Rotation[k] = zone.F32( def + 4 + k * 4 );
				for ( uint k = 0; k < 3; k++ ) ent.Origin[k] = zone.F32( def + 0x14 + k * 4 );
				ent.DestroyFx = NameOf( zone, XAssetType.Fx, zone.U32( def + 0x30 ) );

				uint preset = zone.U32( def + 0x38 );
				if ( zone.IsValid( preset, 4 ) )
				{
					ent.PresetName = zone.String( zone.U32( preset ) )?.TrimStart( ',' );
					ent.Preset = ReadPhysPreset( zone, preset );
				}
				result.Add( ent );
			}
		}
		return result;
	}

	/// <summary>
	/// The destructibles the game's script declares, by the name levels give them. The script's makeType picks a function
	/// by that name and hands it the name or a colour; the function builds the type with calls that each add to the last
	/// thing made: a create starts the object, a part starts another part, a state adds a state to the last part, and the
	/// rest (effects, sounds, an explosion) belong to the last state.
	/// </summary>
	public static Dictionary<string, DestructibleType> ReadDestructibleTypes( string script )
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

			var type = BuildDestructible( function.Body, variables );
			if ( type is null || type.Parts.Count == 0 ) continue;
			type.Name = name;
			types[name] = type;
		}
		return types;
	}

	static DestructibleType BuildDestructible( string body, Dictionary<string, object> variables )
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
					type = new DestructibleType { BaseTag = Text( 1 ) };
					type.Parts.Add( [last = new DestructibleState { Health = Number( 2 ), DamageCause = Text( 5 ) }] );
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
					// the game picks one of the groups a state's effects are in; the first stands for them all here
					if ( Number( 4 ) is not > 0 ) last.Fx.Add( (fx, Text( 0 ), a.Count < 3 || a[2] is not false, Text( 3 )?.ToLowerInvariant()) );
					break;
				case "destructible_loopfx" when last is not null && Text( 1 ) is { } loopFx:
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
					// the fourth is the multiplayer game's range, the third the campaign's
					last.Explodes = true;
					(last.ForceMin, last.ForceMax, last.Range, last.MinDamage, last.MaxDamage) = (Number( 0 ) ?? 0, Number( 1 ) ?? 0, Number( 3 ) ?? Number( 2 ) ?? 0, Number( 4 ) ?? 0, Number( 5 ) ?? 0);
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
