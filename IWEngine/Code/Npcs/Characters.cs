using IWEngine.Formats;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace IWEngine;

/// <summary>Someone's looks: a body and what is put on it, in the order it is put on.</summary>
sealed class CharacterData
{
	public string Name, Body, Voice;
	public List<string> Parts = [];
	/// <summary>The hat that comes off when the head is hit, also one of the parts, or null.</summary>
	public string Hat;
}

/// <summary>A kind of soldier: whose side it is on, what it carries, how it fights and who it can look like.</summary>
sealed class SoldierData
{
	public string Name, Team, Kind, Weapon, SecondaryWeapon, Sidearm, Grenade;
	public float Accuracy = 0.2f;
	public int Health = 150, Grenades;
	/// <summary>The distances it likes to fight at, and how far beyond each it will still put up with.</summary>
	public float EngageMin = 128, EngageMinFalloff, EngageMax = 512, EngageMaxFalloff = 1024;
	public List<string> Characters = [];
	public bool Friendly => string.Equals( Team, "allies", StringComparison.OrdinalIgnoreCase );
	public bool Dog => string.Equals( Kind, "dog", StringComparison.OrdinalIgnoreCase );
}

public abstract partial class IWGameMount
{
	const string SoldierFolder = "aitype/", CharacterFolder = "character/", RagdollFile = "ragdoll.cfg";

	readonly ConcurrentDictionary<string, SoldierData> _soldiers = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, CharacterData> _characters = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, Rig> _rigs = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, AnimData> _anims = new( StringComparer.OrdinalIgnoreCase );
	RagdollData _ragdoll;

	void ForgetNpcs()
	{
		_soldiers.Clear();
		_characters.Clear();
		_rigs.Clear();
		_anims.Clear();
		_ragdoll = null;
	}

	/// <summary>Takes down the soldiers and characters a zone describes, as it is read for the first time.</summary>
	void NoteNpcs( Zone zone, string name )
	{
		if ( name is null ) return;
		bool soldier = name.StartsWith( SoldierFolder, StringComparison.OrdinalIgnoreCase );
		if ( soldier || name.StartsWith( CharacterFolder, StringComparison.OrdinalIgnoreCase ) )
		{
			var key = PathUtil.StripExtension( name[(soldier ? SoldierFolder : CharacterFolder).Length..] );
			if ( soldier ? _soldiers.ContainsKey( key ) : _characters.ContainsKey( key ) ) return;
			if ( zone.ReadRawFile( name ) is not { Length: > 0 } text ) return;
			if ( soldier ) { if ( ReadSoldier( key, text ) is { } data ) _soldiers.TryAdd( key, data ); }
			else if ( ReadCharacter( key, text ) is { } data ) _characters.TryAdd( key, data );
		}
		else if ( _ragdoll is null && name.Equals( RagdollFile, StringComparison.OrdinalIgnoreCase ) && zone.ReadRawFile( name ) is { } config ) _ragdoll = RagdollData.Read( config );
	}

	/// <summary>What a script's main function says, without what follows it.</summary>
	static string Main( string text )
	{
		int end = text.IndexOf( "\nprecache", StringComparison.OrdinalIgnoreCase );
		return end < 0 ? text : text[..end];
	}

	static SoldierData ReadSoldier( string name, string text )
	{
		text = Main( text );
		var set = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		foreach ( Match m in Regex.Matches( text, @"self\.(\w+)\s*=\s*""?([^"";]*)""?\s*;" ) ) set[m.Groups[1].Value] = m.Groups[2].Value.Trim();
		string Text( string key ) => set.GetValueOrDefault( key ) is { Length: > 0 } value ? value : null;
		float Number( string key, float otherwise ) => float.TryParse( Text( key ), System.Globalization.CultureInfo.InvariantCulture, out float value ) ? value : otherwise;
		(float, float)? Pair( string call )
		{
			var m = Regex.Match( text, call + @"\(\s*([-\d.]+)\s*,\s*([-\d.]+)", RegexOptions.IgnoreCase );
			return m.Success ? (float.Parse( m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture ), float.Parse( m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture )) : null;
		}

		var data = new SoldierData
		{
			Name = name, Team = Text( "team" ), Kind = Text( "type" ), Weapon = Text( "weapon" ), SecondaryWeapon = Text( "secondaryweapon" ),
			Sidearm = Text( "sidearm" ), Grenade = Text( "grenadeWeapon" ), Accuracy = Number( "accuracy", 0.2f ), Health = (int)Number( "health", 150 ), Grenades = (int)Number( "grenadeAmmo", 0 ),
		};
		if ( Pair( "setEngagementMinDist" ) is var (min, under) ) (data.EngageMin, data.EngageMinFalloff) = (min, under);
		if ( Pair( "setEngagementMaxDist" ) is var (max, over) ) (data.EngageMax, data.EngageMaxFalloff) = (max, over);
		foreach ( Match m in Regex.Matches( text, @"character\\(\w+)::main", RegexOptions.IgnoreCase ) )
			if ( !data.Characters.Contains( m.Groups[1].Value ) ) data.Characters.Add( m.Groups[1].Value );
		return data.Characters.Count == 0 || data.Team is null ? null : data;
	}

	static CharacterData ReadCharacter( string name, string text )
	{
		text = Main( text );
		var body = Regex.Match( text, @"self\s+setModel\(\s*""([^""]+)""", RegexOptions.IgnoreCase );
		if ( !body.Success ) return null;
		var data = new CharacterData { Name = name, Body = body.Groups[1].Value };
		var voice = Regex.Match( text, @"self\.voice\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase );
		if ( voice.Success ) data.Voice = voice.Groups[1].Value;
		foreach ( Match m in Regex.Matches( text, @"self\s+attach\(\s*""([^""]+)""", RegexOptions.IgnoreCase ) ) data.Parts.Add( m.Groups[1].Value );
		var hat = Regex.Match( text, @"self\.hatModel\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase );
		if ( hat.Success ) data.Parts.Add( data.Hat = hat.Groups[1].Value );
		return data;
	}

	internal SoldierData GetSoldier( string name ) => name is not null && _soldiers.TryGetValue( name, out var data ) ? data : null;
	internal CharacterData GetCharacter( string name ) => name is not null && _characters.TryGetValue( name, out var data ) ? data : null;
	internal RagdollData Ragdoll => _ragdoll;

	internal static string CharacterPath( string character ) => "characters/" + SafeName( character );
	internal static string SoldierPath( string soldier ) => $"entities/npcs/{SafeName( soldier )}.prefab";

	/// <summary>An animation of the game's by name, read once, or null.</summary>
	internal AnimData GetAnim( string name ) => _anims.GetOrAdd( name, n => Find( XAssetType.XAnim, n, out var zone, out var address ) ? zone.ReadAnim( address ) : null );

	XModelData ReadModel( string name ) => Find( XAssetType.XModel, name, out var zone, out var address ) ? zone.ReadModel( address ) : null;

	/// <summary>The skeleton of a character with everything it wears, or null if its body is missing.</summary>
	internal Rig GetRig( string character )
	{
		if ( character is null ) return null;
		if ( _rigs.TryGetValue( character, out var rig ) ) return rig;
		ReadCharacterModels( character, out rig );
		return rig;
	}

	/// <summary>
	/// Reads a character's models and joins their skeletons. What it wears hangs from the body's bone that the game puts
	/// heads and hats on, when it has no bones in common with what is there.
	/// </summary>
	internal List<(XModelData Model, int[] Bones)> ReadCharacterModels( string character, out Rig rig )
	{
		rig = null;
		if ( GetCharacter( character ) is not { } data || ReadModel( data.Body ) is not { Bones.Count: > 0 } body ) return null;
		rig = new Rig( this );
		var models = new List<(XModelData, int[])> { (body, rig.Join( body )) };
		foreach ( var part in data.Parts )
			if ( ReadModel( part ) is { Bones.Count: > 0 } model && rig.Join( model, "j_head" ) is { } map ) models.Add( (model, map) );
		rig = _rigs.GetOrAdd( character, rig );
		return models;
	}

	/// <summary>
	/// The weapon of the mount's that stands for one a soldier is given. The campaign's names for guns are not the multiplayer
	/// game's, which are the ones mounted where there are both.
	/// </summary>
	internal string SoldierWeapon( SoldierData soldier )
	{
		foreach ( var name in new[] { soldier.Weapon, soldier.SecondaryWeapon, soldier.Sidearm } )
			if ( UsableWeapon( name ) is { } found ) return found;
		return null;
	}

	internal string UsableWeapon( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		var plain = name.Replace( "_grunt", "" ).Replace( "_basic", "" ).Replace( "_woodland", "" ).Replace( "_cgoship", "" );
		string[] tries =
		[
			name + "_mp", name, plain + "_mp", plain, plain.Replace( "_grenadier", "_gl" ) + "_mp", plain.Replace( "_grenadier", "" ) + "_mp",
			plain.Replace( "_sd", "_silencer" ) + "_mp", plain.Replace( "m14_scoped_silencer", "m21" ).Replace( "m14_scoped", "m21" ) + "_mp", plain.Split( '_' )[0] + "_mp",
		];
		return tries.FirstOrDefault( t => GetWeaponData( t ) is { Thrown: null } w && IsUsable( w ) );
	}

	/// <summary>Soldiers with a part in a story and nothing else to them: passengers, the dead, the wounded, and those seen only from the air.</summary>
	static readonly string[] Extras = ["_ac130_", "_coup_", "_dead_", "_dmg", "_gimp", "_vip", "_jeepride", "civilian_", "_at_rpg7", "_stinger", "_silencer", "_nvg", "_maskup", "_no_helmet", "_ghillie_sniper"];

	void MountNpcs( MountContext context )
	{
		var looks = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var soldier in _soldiers.Values.OrderBy( s => s.Name, StringComparer.OrdinalIgnoreCase ) )
		{
			soldier.Characters.RemoveAll( c => GetCharacter( c ) is not { } look || !Has( XAssetType.XModel, look.Body ) );
			if ( soldier.Characters.Count == 0 ) continue;
			foreach ( var character in soldier.Characters )
				if ( looks.Add( character ) ) context.Add( ResourceType.Model, CharacterPath( character ), new CharacterLoader( character ) );
			if ( Extras.Any( e => soldier.Name.Contains( e, StringComparison.OrdinalIgnoreCase ) ) || !soldier.Dog && SoldierWeapon( soldier ) is null ) continue;
			var loader = new SoldierLoader( soldier.Name );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, SoldierPath( soldier.Name ), loader );
		}
	}

	static readonly (string Part, string Title)[] SoldierSides =
	[
		("hero_price", "Captain Price"), ("hero_gaz", "Gaz"), ("hero_mark", "Griggs"), ("hero_kamarov", "Sergeant Kamarov"), ("hero_vasquez", "Lieutenant Vasquez"),
		("nvg_marine", "Marine (Night)"), ("marine_woodland", "Marine (Woodland)"), ("marine", "Marine"), ("blackkit", "SAS (Black Kit)"), ("sas_woodland", "SAS"),
		("ally_russian", "Loyalist"), ("enemy_arab", "OpFor"), ("enemy_merc", "Ultranationalist Elite"), ("enemy_opforce", "Ultranationalist"),
		("pilot_velinda", "Pilot Pelayo"), ("pilot_zach", "Pilot"), ("sonofzakhaev", "Victor Zakhaev"), ("al_asad", "Khaled Al-Asad"), ("zakhaev", "Imran Zakhaev"),
	];

	/// <summary>What to call a kind of soldier, from its name in the game: whose it is and what it fights with.</summary>
	internal string SoldierTitle( SoldierData soldier )
	{
		if ( soldier.Dog ) return "Attack Dog";
		var side = SoldierSides.FirstOrDefault( s => soldier.Name.Contains( s.Part, StringComparison.OrdinalIgnoreCase ) );
		var title = side.Title ?? soldier.Name.Replace( '_', ' ' );
		if ( side.Part?.StartsWith( "hero" ) == true )
			return soldier.Name.Contains( "blackkit" ) ? title + " (Black Kit)" : soldier.Name.Contains( "woodland" ) ? title + " (Woodland)" : soldier.Name.Contains( "ghillie" ) ? title + " (Ghillie)" : title;
		var role = soldier.Name.Split( '_' ) switch
		{
			var p when p.Contains( "lmg" ) => "Machine Gunner",
			var p when p.Contains( "smg" ) => "Submachine Gunner",
			var p when p.Contains( "shtgn" ) => "Shotgunner",
			var p when p.Contains( "snpr" ) => "Sniper",
			var p when p.Contains( "pstl" ) => "Pistolman",
			var p when p.Contains( "ar" ) => "Rifleman",
			_ => null,
		};
		return role is null ? title : $"{title} {role}, {WeaponTitle( GetWeaponData( SoldierWeapon( soldier ) ) )}";
	}
}
