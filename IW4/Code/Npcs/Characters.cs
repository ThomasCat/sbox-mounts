using IW4.Formats;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace IW4;

/// <summary>Someone's looks: a body and what is put on it, in the order it is put on.</summary>
sealed class CharacterData
{
	public string Name, Body, Voice;
	public List<string> Parts = [];
	/// <summary>The game's list of heads it gives one of to whoever looks like this, or null for one whose head is always the same.</summary>
	public string Heads;
	/// <summary>The hat that comes off when the head is hit, also one of the parts, or null.</summary>
	public string Hat;
}

/// <summary>A kind of soldier: whose side it is on, what it carries, how it fights and who it can look like.</summary>
sealed class SoldierData
{
	public string Name, Team, Kind, SecondaryWeapon, Sidearm, Grenade;
	/// <summary>The weapons he is given one of.</summary>
	public List<string> Weapons = [];
	public float Accuracy = 0.2f;
	public int Health = 150, Grenades;
	/// <summary>The distances it likes to fight at, and how far beyond each it will still put up with.</summary>
	public float EngageMin = 128, EngageMinFalloff, EngageMax = 512, EngageMaxFalloff = 1024;
	public List<string> Characters = [];
	public bool Friendly => string.Equals( Team, "allies", StringComparison.OrdinalIgnoreCase );
	public bool Dog => string.Equals( Kind, "dog", StringComparison.OrdinalIgnoreCase );
}

public sealed partial class Mw2Mount
{
	const string SoldierFolder = "aitype/", CharacterFolder = "character/", HeadFolder = "xmodelalias/", RagdollFile = "ragdoll.cfg";

	readonly ConcurrentDictionary<string, SoldierData> _soldiers = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, CharacterData> _characters = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>The lists of heads that characters of a kind share.</summary>
	readonly ConcurrentDictionary<string, List<string>> _heads = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, Rig> _rigs = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, AnimData> _anims = new( StringComparer.OrdinalIgnoreCase );
	RagdollData _ragdoll;

	void ForgetNpcs()
	{
		_soldiers.Clear();
		_characters.Clear();
		_heads.Clear();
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
			if ( ZoneReader.ReadRawFile( zone, name ) is not { Length: > 0 } text ) return;
			if ( soldier ) { if ( ReadSoldier( key, text ) is { } data ) _soldiers.TryAdd( key, data ); }
			else if ( ReadCharacter( key, text ) is { } data ) _characters.TryAdd( key, data );
		}
		else if ( name.StartsWith( HeadFolder, StringComparison.OrdinalIgnoreCase ) )
		{
			var key = PathUtil.StripExtension( name[HeadFolder.Length..] );
			if ( _heads.ContainsKey( key ) || ZoneReader.ReadRawFile( zone, name ) is not { Length: > 0 } text ) return;
			_heads.TryAdd( key, Regex.Matches( Main( text ), @"a\[\d+\]\s*=\s*""([^""]+)""" ).Select( m => m.Groups[1].Value ).ToList() );
		}
		else if ( _ragdoll is null && name.Equals( RagdollFile, StringComparison.OrdinalIgnoreCase ) && ZoneReader.ReadRawFile( zone, name ) is { } config ) _ragdoll = RagdollData.Read( config );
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
			Name = name,
			Team = Text( "team" ),
			Kind = Text( "type" ),
			SecondaryWeapon = Text( "secondaryweapon" ),
			Sidearm = Text( "sidearm" ),
			Grenade = Text( "grenadeWeapon" ),
			Accuracy = Number( "accuracy", 0.2f ),
			Health = (int)Number( "health", 150 ),
			Grenades = (int)Number( "grenadeAmmo", 0 ),
		};
		if ( Pair( "setEngagementMinDist" ) is var (min, under) ) (data.EngageMin, data.EngageMinFalloff) = (min, under);
		if ( Pair( "setEngagementMaxDist" ) is var (max, over) ) (data.EngageMax, data.EngageMaxFalloff) = (max, over);
		foreach ( Match m in Regex.Matches( text, @"self\.weapon\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase ) )
			if ( !data.Weapons.Contains( m.Groups[1].Value ) ) data.Weapons.Add( m.Groups[1].Value );
		// the scripts are full of one that picks a gun, whose name is as a look's would be
		foreach ( Match m in Regex.Matches( text, @"(?<!codescripts\\)character\\(\w+)::main", RegexOptions.IgnoreCase ) )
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
		var heads = Regex.Match( text, @"attachHead\(\s*""[^""]*""\s*,\s*xmodelalias\\(\w+)::main", RegexOptions.IgnoreCase );
		if ( heads.Success ) data.Heads = heads.Groups[1].Value;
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
	internal AnimData GetAnim( string name ) => _anims.GetOrAdd( name, n => Find( XAssetType.XAnim, n, out var zone, out var address ) ? ZoneReader.ReadAnim( zone, address ) : null );

	XModelData ReadModel( string name ) => Find( XAssetType.XModel, name, out var zone, out var address ) ? ZoneReader.ReadModel( zone, address ) : null;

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

	/// <summary>What the names of the campaign's guns have on them for their paint and who carries them, which multiplayer's do not.</summary>
	static readonly HashSet<string> Paint = new( StringComparer.OrdinalIgnoreCase )
		{ "grunt", "basic", "arctic", "desert", "digital", "woodland", "cloth", "airport", "shepherd", "scripted", "attach", "fgrip", "motion", "tracker" };

	/// <summary>Guns the two games have under names of their own.</summary>
	static readonly Dictionary<string, string> OtherNames = new( StringComparer.OrdinalIgnoreCase )
	{
		["scar_h"] = "scar",
		["m4m203"] = "m4",
		["m14_scoped"] = "m21",
		["m21_scoped"] = "m21",
		["mp5"] = "mp5k",
	};

	/// <summary>Those of the mount's weapons that stand for the ones a soldier is given, or for his second or his pistol if none does.</summary>
	internal List<string> SoldierWeapons( SoldierData soldier )
	{
		var guns = soldier.Weapons.Select( UsableWeapon ).Where( w => w is not null ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
		if ( guns.Count == 0 && (UsableWeapon( soldier.SecondaryWeapon ) ?? UsableWeapon( soldier.Sidearm )) is { } other ) guns.Add( other );
		return guns;
	}

	/// <summary>
	/// The mount's weapon that stands for one of the campaign's. Where both games have a gun it is multiplayer's that is
	/// mounted, with one thing fitted to it at most.
	/// </summary>
	internal string UsableWeapon( string name )
	{
		if ( string.IsNullOrEmpty( name ) || name is "none" ) return null;
		bool Usable( string weapon ) => GetWeaponData( weapon ) is { Thrown: null, Launched: null } w && Streaks.Of( weapon ) is null && IsUsable( w );

		var parts = name.Split( '_' ).Where( p => !Paint.Contains( p ) )
			.Select( p => p.ToLowerInvariant() switch { "grenadier" or "m203" => "gl", "silenced" or "sd" => "silencer", var other => other } ).ToList();
		var fitted = parts.Where( Attachments.Contains ).Where( a => !AttachmentsLeftOut.Contains( a ) ).ToList();
		var gun = string.Join( '_', parts.Where( p => !Attachments.Contains( p ) && p is not ("mars" or "scope" or "mt") ) );
		if ( OtherNames.TryGetValue( gun, out var known ) )
		{
			// a campaign gun that multiplayer has nothing for is mounted as it is
			if ( Usable( name ) ) return name;
			if ( gun == "m4m203" && fitted.Count == 0 ) fitted.Add( "gl" );
			gun = known;
		}
		foreach ( var part in fitted )
			if ( Usable( $"{gun}_{part}_mp" ) ) return $"{gun}_{part}_mp";
		return Usable( gun + "_mp" ) ? gun + "_mp" : Usable( name ) ? name : Usable( gun ) ? gun : null;
	}

	/// <summary>What the campaign has for a gun of multiplayer's: the one of the same name, or failing that any of that gun.</summary>
	internal WeaponData CampaignData( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		static bool Known( WeaponData w ) => w is { Kind: WeaponKind.Bullet } && w.AccuracyGraphs[1] is not null;
		var plain = name.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) ? name[..^3] : name;
		if ( GetWeaponData( plain ) is { } same && Known( same ) ) return same;
		var gun = plain.Split( '_' )[0] is var first && first == "mp5k" ? "mp5" : first;
		return _weaponData.Values.Where( w => Known( w ) && w.Name?.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) == false && w.Name.Split( '_' )[0].Equals( gun, StringComparison.OrdinalIgnoreCase ) )
			.OrderBy( w => w.Name.Length ).ThenBy( w => w.Name, StringComparer.Ordinal ).FirstOrDefault();
	}

	/// <summary>
	/// Soldiers with a part in a story and nothing else to them: passengers, the wounded, and those seen only from far off.
	/// Those with a shield or a rocket launcher fight in ways that are not here.
	/// </summary>
	static readonly string[] Extras =
	[
		"civilian_", "media_", "_vip_", "_drone", "_dmg", "_wounded", "_beaten", "_driver", "_grabteam_", "_translator", "_trainee", "_casual", "_welder", "_sitter",
		"_trailer", "_unarmed", "_no_gun", "_no_goggle", "_dive", "_zodiac", "_faust", "_riot", "_rpg", "_at4", "team3_", "mod_gal_",
	];

	/// <summary>
	/// The game gives whoever has one of these looks a head out of a list as they appear. Each body with each head is a
	/// look of its own here, the first of them under the name the game has.
	/// </summary>
	void DealHeads()
	{
		foreach ( var (name, look) in _characters.ToList() )
		{
			if ( look.Heads is null || !_heads.TryGetValue( look.Heads, out var heads ) ) continue;
			var known = heads.Where( h => Has( XAssetType.XModel, h ) ).ToList();
			var all = new List<string>();
			for ( int i = 0; i < known.Count; i++ )
			{
				var key = i == 0 ? name : $"{name}_head{i + 1}";
				_characters[key] = new CharacterData { Name = key, Body = look.Body, Voice = look.Voice, Hat = look.Hat, Parts = [known[i], .. look.Parts] };
				all.Add( key );
			}
			if ( all.Count == 0 ) continue;
			foreach ( var soldier in _soldiers.Values )
				if ( soldier.Characters.FindIndex( c => c.Equals( name, StringComparison.OrdinalIgnoreCase ) ) is var at and >= 0 )
				{
					soldier.Characters.RemoveAt( at );
					soldier.Characters.InsertRange( at, all );
				}
		}
	}

	void MountNpcs( MountContext context )
	{
		DealHeads();
		var looks = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var titles = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var soldier in _soldiers.Values.OrderBy( s => s.Name, StringComparer.OrdinalIgnoreCase ) )
		{
			soldier.Characters.RemoveAll( c => GetCharacter( c ) is not { } look || !Has( XAssetType.XModel, look.Body ) );
			if ( soldier.Characters.Count == 0 ) continue;
			foreach ( var character in soldier.Characters )
				if ( looks.Add( character ) ) context.Add( ResourceType.Model, CharacterPath( character ), new CharacterLoader( character ) );
			if ( Extras.Any( e => soldier.Name.Contains( e, StringComparison.OrdinalIgnoreCase ) ) || !soldier.Dog && SoldierWeapons( soldier ).Count == 0 ) continue;
			// some are in the game twice over
			if ( !titles.Add( SoldierTitle( soldier ) ) ) continue;
			var loader = new SoldierLoader( soldier.Name );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, SoldierPath( soldier.Name ), loader );
		}
	}

	static readonly (string Part, string Title)[] SoldierSides =
	[
		("hero_dunn", "Corporal Dunn"), ("hero_foley", "Sergeant Foley"), ("hero_ghost_arctic", "Ghost (Arctic)"), ("hero_ghost_forest", "Ghost (Forest)"),
		("hero_ghost_socom", "Ghost (SOCOM)"), ("hero_ghost_udt", "Ghost (Diver)"), ("hero_makarov", "Makarov"), ("hero_nikolai", "Nikolai"),
		("hero_price_afghan", "Captain Price (Desert)"), ("hero_price_arctic_gasmask", "Captain Price (Gas Mask)"), ("hero_price_arctic", "Captain Price (Arctic)"),
		("hero_price_gulag", "Captain Price (Gulag)"), ("hero_shepherd", "General Shepherd"), ("hero_soap_arctic", "Captain MacTavish (Arctic)"),
		("hero_soap_socom", "Captain MacTavish (SOCOM)"), ("hero_soap_udt", "Captain MacTavish (Diver)"), ("villian_shepherd", "General Shepherd (Enemy)"),
		// before the marines, whose name is in theirs
		("submarine_gasmask", "Submarine Crew (Gas Mask)"), ("submarine", "Submarine Crew"),
		("airport_comrad", "Makarov's Man"), ("marine_woodland", "Marine (Woodland)"), ("marine", "Marine"), ("pilot_velinda", "Pilot Pelayo"), ("pilot_zach", "Pilot"),
		("sas_ghillie", "SAS Sniper (Ghillie)"), ("seal_udt", "Navy SEAL"), ("socom", "Task Force 141 (SOCOM)"), ("tf_141_arctic", "Task Force 141 (Arctic)"),
		("tf_141_desert", "Task Force 141 (Desert)"), ("tf_141_forest", "Task Force 141 (Forest)"), ("us_army", "Army Ranger"),
		("enemy_afghan", "OpFor"), ("enemy_opforce", "OpFor"), ("enemy_airborne", "Russian Airborne"), ("airport_security", "Airport Security"), ("enemy_arctic", "Russian (Arctic)"),
		("desert_elite_pilot", "Shadow Company Pilot"), ("desert_elite", "Shadow Company"), ("enemy_favela", "Militia"), ("enemy_fsb", "FSB"), ("ghillie_sniper", "Sniper (Ghillie)"),
		("juggernaut_arab", "Juggernaut (OpFor)"), ("juggernaut_russian", "Juggernaut (Russian)"), ("juggernaut", "Juggernaut"), ("enemy_merc", "Ultranationalist"),
		("enemy_pmc", "Mercenary"),
	];

	/// <summary>What to call a kind of soldier, from its name in the game: whose it is and what it fights with.</summary>
	internal string SoldierTitle( SoldierData soldier )
	{
		if ( soldier.Dog ) return "Attack Dog";
		var side = SoldierSides.FirstOrDefault( s => soldier.Name.Contains( s.Part, StringComparison.OrdinalIgnoreCase ) );
		var title = side.Title ?? soldier.Name.Replace( '_', ' ' );
		if ( SoldierWeapons( soldier ) is not [var weapon, ..] || GetWeaponData( weapon ) is not { } data ) return title;
		if ( side.Part?.StartsWith( "hero" ) == true || side.Part?.StartsWith( "jugg" ) == true || title.Contains( "Pilot" ) || title.Contains( "Sniper" ) || title.Contains( "Shepherd" ) ) return title;
		var role = data.Class switch
		{
			WeaponClass.MachineGun => "Machine Gunner",
			WeaponClass.Smg => "Submachine Gunner",
			WeaponClass.Spread => "Shotgunner",
			WeaponClass.Sniper => "Sniper",
			WeaponClass.Pistol => "Pistolman",
			_ => "Rifleman",
		};
		// one who may turn up with any of several is not called after the first
		static string Plain( string name ) => string.Join( '_', name.Split( '_' ).Where( p => !Attachments.Contains( p ) ) );
		var gun = Plain( weapon );
		return SoldierWeapons( soldier ).All( w => Plain( w ) == gun ) ? $"{title} {role}, {WeaponTitle( GetWeaponData( gun ) ?? data )}" : $"{title} {role}";
	}
}
