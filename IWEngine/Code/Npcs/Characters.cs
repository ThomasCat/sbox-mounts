using IWEngine.Formats;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace IWEngine;

/// <summary>Someone's looks: a body and what is put on it, in the order it is put on.</summary>
sealed class CharacterData
{
	public string Name, Body, Voice;
	public List<string> Parts = [];
	/// <summary>The game's list of heads it gives one of to whoever looks like this, or null for one whose head is always the same.</summary>
	public string Heads;
	/// <summary>The hat that comes off when the head is hit, also one of the parts, or null.</summary>
	public string Hat;
	/// <summary>In World at War bodies, hats and gear are dealt from lists as heads are.</summary>
	public string Bodies, Hats, Gear;
	/// <summary>
	/// What World at War puts in place of parts that are shot off: the torsos and legs by their names in its scripts, and
	/// the limbs that fly off. Each is a model or a list of them. Null for someone who stays whole.
	/// </summary>
	public Dictionary<string, string> Wounds;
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
	/// <summary>One of World at War's dead, who carry nothing and want only to get at whoever is alive.</summary>
	public bool Undead => Name.Contains( "zombie", StringComparison.OrdinalIgnoreCase );
	public bool Zombie => Undead && !Dog;
	public bool Armed => !Undead && !Dog;
}

public abstract partial class IWGameMount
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
			if ( zone.ReadRawFile( name ) is not { Length: > 0 } text ) return;
			if ( soldier ) { if ( ReadSoldier( key, text ) is { } data ) _soldiers.TryAdd( key, data ); }
			else if ( ReadCharacter( key, text ) is { } data ) _characters.TryAdd( key, data );
		}
		else if ( name.StartsWith( HeadFolder, StringComparison.OrdinalIgnoreCase ) )
		{
			var key = PathUtil.StripExtension( name[HeadFolder.Length..] );
			if ( _heads.ContainsKey( key ) || zone.ReadRawFile( name ) is not { Length: > 0 } text ) return;
			_heads.TryAdd( key, Regex.Matches( Main( text ), @"a\[\d+\]\s*=\s*""([^""]+)""" ).Select( m => m.Groups[1].Value ).ToList() );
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
			Name = name, Team = Text( "team" ), Kind = Text( "type" ), SecondaryWeapon = Text( "secondaryweapon" ),
			Sidearm = Text( "sidearm" ), Grenade = Text( "grenadeWeapon" ), Accuracy = Number( "accuracy", 0.2f ), Health = (int)Number( "health", 150 ), Grenades = (int)Number( "grenadeAmmo", 0 ),
		};
		if ( Pair( "setEngagementMinDist" ) is var (min, under) ) (data.EngageMin, data.EngageMinFalloff) = (min, under);
		if ( Pair( "setEngagementMaxDist" ) is var (max, over) ) (data.EngageMax, data.EngageMaxFalloff) = (max, over);
		foreach ( Match m in Regex.Matches( text, @"self\.weapon\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase ) )
			if ( !data.Weapons.Contains( m.Groups[1].Value ) ) data.Weapons.Add( m.Groups[1].Value );
		// Modern Warfare 2's scripts are full of one that picks a gun, whose name is as a look's would be
		foreach ( Match m in Regex.Matches( text, @"(?<!codescripts\\)character\\(\w+)::main", RegexOptions.IgnoreCase ) )
			if ( !data.Characters.Contains( m.Groups[1].Value ) ) data.Characters.Add( m.Groups[1].Value );
		return data.Characters.Count == 0 || data.Team is null ? null : data;
	}

	static CharacterData ReadCharacter( string name, string text )
	{
		text = Main( text );
		var body = Regex.Match( text, @"self\s+setModel\(\s*""([^""]+)""", RegexOptions.IgnoreCase );
		var bodies = Regex.Match( text, @"setModelFromArray\(\s*xmodelalias\\(\w+)::main", RegexOptions.IgnoreCase );
		if ( !body.Success && !bodies.Success ) return null;
		var data = new CharacterData { Name = name, Body = body.Success ? body.Groups[1].Value : null, Bodies = bodies.Success ? bodies.Groups[1].Value : null };
		var voice = Regex.Match( text, @"self\.voice\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase );
		if ( voice.Success ) data.Voice = voice.Groups[1].Value;
		foreach ( Match m in Regex.Matches( text, @"self\s+attach\(\s*""([^""]+)""", RegexOptions.IgnoreCase ) ) data.Parts.Add( m.Groups[1].Value );
		var heads = Regex.Match( text, @"attachHead\(\s*""[^""]*""\s*,\s*xmodelalias\\(\w+)::main", RegexOptions.IgnoreCase );
		if ( heads.Success ) data.Heads = heads.Groups[1].Value;
		var hat = Regex.Match( text, @"self\.hatModel\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase );
		if ( hat.Success ) data.Parts.Add( data.Hat = hat.Groups[1].Value );

		// World at War names each thing worn, out of a list or not, before it is put on
		foreach ( Match m in Regex.Matches( text, @"self\.(head|hat|gear)Model\s*=\s*(?:codescripts\\character::randomElement\(\s*xmodelalias\\(\w+)::main|""([^""]+)"")", RegexOptions.IgnoreCase ) )
		{
			var (what, list, model) = (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value, m.Groups[3].Value);
			if ( !Regex.IsMatch( text, $@"attach\(\s*self\.{what}Model", RegexOptions.IgnoreCase ) ) continue;
			if ( list.Length == 0 ) { if ( !data.Parts.Contains( model ) ) data.Parts.Add( model ); }
			else if ( what == "head" ) data.Heads = list;
			else if ( what == "hat" ) data.Hats = list;
			else data.Gear = list;
		}
		foreach ( Match m in Regex.Matches( text, @"self\.((?:torsoDmg|legDmg|gibSpawn)\d)\s*=\s*(?:codescripts\\character::randomElement\(\s*xmodelalias\\(\w+)::main|""([^""]+)"")", RegexOptions.IgnoreCase ) )
			(data.Wounds ??= new( StringComparer.OrdinalIgnoreCase ))[m.Groups[1].Value] = m.Groups[2].Length > 0 ? m.Groups[2].Value : m.Groups[3].Value;
		return data;
	}

	internal SoldierData GetSoldier( string name ) => name is not null && _soldiers.TryGetValue( name, out var data ) ? data : null;
	internal CharacterData GetCharacter( string name ) => name is not null && _characters.TryGetValue( name, out var data ) ? data : null;
	internal RagdollData Ragdoll => _ragdoll;

	/// <summary>
	/// The health the campaign gives him is for the campaign's weapons. Those he is up against are multiplayer's, which do
	/// half of it in Call of Duty 4 and less in Modern Warfare 2, where an AK-47's bullet is 40 and the campaign has 100. So
	/// he has his share, and takes as many hits as he should. Those the story needs alive have less than others in the game,
	/// which keeps them from dying some other way. A dog has the three quarters the game leaves it on its normal setting.
	/// </summary>
	internal virtual float HealthOf( SoldierData data )
	{
		float stronger = Engine < 4 ? 2 : 2.5f;
		return data.Dog ? MathF.Max( data.Health * 0.75f / stronger, 1 ) : MathF.Max( data.Health, 150 ) / stronger;
	}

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

	/// <summary>The skeleton of a model that is not a character, to play animations on, or null.</summary>
	internal Rig RigOf( string model )
	{
		if ( ReadModel( model ) is not { Bones.Count: > 0 } data ) return null;
		var rig = new Rig( this );
		rig.Join( data );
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
	/// One of these animations by chance, of those the game has: they share most, and each has some the other does not. Null
	/// if it has none of them.
	/// </summary>
	internal string AnyAnim( params string[] names ) => names.Where( n => Has( XAssetType.XAnim, n ) ).ToList() is { Count: > 0 } known ? Game.Random.FromList( known ) : null;
	/// <summary>The first of these animations that the game has.</summary>
	internal string FirstAnim( params string[] names ) => names.FirstOrDefault( n => Has( XAssetType.XAnim, n ) );

	/// <summary>Those of the mount's weapons that stand for the ones a soldier is given, or for his second or his pistol if none does.</summary>
	internal List<string> SoldierWeapons( SoldierData soldier )
	{
		var guns = soldier.Weapons.Select( UsableWeapon ).Where( w => w is not null ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
		if ( guns.Count == 0 && (UsableWeapon( soldier.SecondaryWeapon ) ?? UsableWeapon( soldier.Sidearm )) is { } other ) guns.Add( other );
		return guns;
	}

	/// <summary>
	/// The mount's weapon that stands for one of the campaign's, or null. Where both the campaign and multiplayer have a gun
	/// it is multiplayer's that is mounted, and their names for it are not the same.
	/// </summary>
	internal abstract string UsableWeapon( string name );
	/// <summary>What says how well a computer's soldier shoots a gun and what it does to a player then: the gun itself, or another that stands for it.</summary>
	internal virtual WeaponData SoldierNumbers( string weapon ) => GetWeaponData( weapon );
	/// <summary>The damage a computer's soldier does a player with a gun, or what is given where the game does not say.</summary>
	internal float PlayerDamage( string weapon, float otherwise ) =>
		SoldierNumbers( weapon ) is { PlayerDamage: > 0 } numbers ? numbers.PlayerDamage : Engine < 4 && GetWeaponData( weapon ) is { } data ? data.Damage : otherwise;
	/// <summary>Whose voice an enemy has who is given none of his own.</summary>
	internal abstract string EnemyVoice { get; }

	/// <summary>What the names have in them of soldiers with a part in a story and nothing else to them.</summary>
	private protected abstract string[] Extras { get; }
	/// <summary>Whose a soldier is, by what his name in the game has in it. The first that fits counts.</summary>
	private protected abstract (string Part, string Title)[] SoldierSides { get; }
	/// <summary>What to call a kind of soldier besides whose he is: what he fights with.</summary>
	private protected abstract string SoldierTitle( SoldierData soldier, string part, string title );

	/// <summary>
	/// The game gives whoever has one of these looks a head out of a list as they appear. Each body with each head is a
	/// look of its own here, the first of them under the name the game has. Where bodies, hats and gear are dealt as well,
	/// each look has the next of every one of them.
	/// </summary>
	void DealHeads()
	{
		foreach ( var (name, look) in _characters.ToList() )
		{
			List<string> bodies = Listed( look.Bodies ), heads = Listed( look.Heads ), hats = Listed( look.Hats ), gear = Listed( look.Gear );
			int looks = Math.Min( new[] { bodies, heads, hats, gear }.Max( l => l.Count ), MostLooks );
			if ( looks == 0 || look.Body is null && bodies.Count == 0 ) continue;
			var all = new List<string>();
			for ( int i = 0; i < looks; i++ )
			{
				string Next( List<string> of ) => of.Count == 0 ? null : of[i % of.Count];
				var key = i == 0 ? name : $"{name}_head{i + 1}";
				_characters[key] = new CharacterData
				{
					Name = key, Body = Next( bodies ) ?? look.Body, Voice = look.Voice, Hat = Next( hats ) ?? look.Hat, Wounds = look.Wounds,
					Parts = [.. new[] { Next( heads ), Next( hats ), Next( gear ) }.Where( p => p is not null ), .. look.Parts],
				};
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

	/// <summary>The models of one of the game's lists that it has.</summary>
	internal List<string> Listed( string list ) => list is not null && _heads.TryGetValue( list, out var all ) ? [.. all.Where( m => Has( XAssetType.XModel, m ) )] : [];

	/// <summary>Adds what a look comes to as parts of it are shot off.</summary>
	private protected virtual void MountWounds( MountContext context, CharacterData look ) { }
	/// <summary>Puts on a soldier what only this game has on its own.</summary>
	internal virtual void Dress( GameObject root, SoldierData soldier ) { }
	/// <summary>Whether the game has kinds of soldier that differ in nothing to be seen, of which one is enough.</summary>
	private protected virtual bool RepeatsSoldiers => Engine >= 4;
	/// <summary>How many looks to make of one whose parts are dealt from lists.</summary>
	private protected virtual int MostLooks => int.MaxValue;
	private protected void AddLook( CharacterData look ) => _characters[look.Name] = look;

	void MountNpcs( MountContext context )
	{
		DealHeads();
		var looks = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var titles = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var wounded = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var soldier in _soldiers.Values.OrderBy( s => s.Name, StringComparer.OrdinalIgnoreCase ) )
		{
			soldier.Characters.RemoveAll( c => GetCharacter( c ) is not { Body: not null } look || !Has( XAssetType.XModel, look.Body ) );
			if ( soldier.Characters.Count == 0 ) continue;
			foreach ( var character in soldier.Characters )
				if ( looks.Add( character ) )
					context.Add( ResourceType.Model, CharacterPath( character ), new CharacterLoader( character ) );
			if ( Extras.Any( e => soldier.Name.Contains( e, StringComparison.OrdinalIgnoreCase ) ) || soldier.Armed && SoldierWeapons( soldier ).Count == 0 ) continue;
			if ( RepeatsSoldiers && !titles.Add( SoldierTitle( soldier ) ) ) continue;
			var loader = new SoldierLoader( soldier.Name );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, SoldierPath( soldier.Name ), loader );
			foreach ( var character in soldier.Characters )
				if ( wounded.Add( character ) ) MountWounds( context, GetCharacter( character ) );
		}
	}

	/// <summary>What to call a kind of soldier, from its name in the game: whose it is and what it fights with.</summary>
	internal string SoldierTitle( SoldierData soldier )
	{
		if ( soldier.Dog && !soldier.Undead ) return "Attack Dog";
		var side = SoldierSides.FirstOrDefault( s => soldier.Name.Contains( s.Part, StringComparison.OrdinalIgnoreCase ) );
		return SoldierTitle( soldier, side.Part ?? "", side.Title ?? soldier.Name.Replace( '_', ' ' ) );
	}
}
