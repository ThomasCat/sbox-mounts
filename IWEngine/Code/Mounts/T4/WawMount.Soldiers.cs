using IWEngine.Formats;

namespace IWEngine.T4;

/// <summary>What World at War's scripts shoot off someone: one thing from each.</summary>
enum Limb : byte { None, RightArm, LeftArm, RightLeg, LeftLeg, BothLegs, Guts }

// What World at War's soldiers are called and fight with, and what is left of them.
public sealed partial class WawMount
{
	internal override string EnemyVoice => "german";
	private protected override bool RepeatsSoldiers => true;
	private protected override int MostLooks => 6;

	/// <summary>Those made for one scene, and those armed with what soldiers here cannot use.</summary>
	private protected override string[] Extras { get; } =
	[
		"_unarmed", "_wounded", "_pow", "_mitch", "_gibhead", "_static", "_farfacial", "_interrogator", "_makinintro", "_wet", "_forsniper", "_special", "_nopack",
		"_soft_helmet", "_navy_", "_pby_", "flamethrower", "bazooka", "panzerschrek", "moisinmolotov", "_nocoat", "_type1", "_type2", "_type3",
	];

	internal override string UsableWeapon( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		var plain = name.ToLowerInvariant().Replace( "_wet", "" ).Replace( "_sailor", "" ).Replace( "type100_smg", "type100smg" ).Replace( "type99_rifle", "type99rifle" )
			.Replace( "type99_lmg", "type99lmg" ).Replace( "mosin_rifle", "mosinrifle" ).Replace( "mg42_bipod", "mg42" );
		string[] tries = [plain + Multiplayer, name];
		return tries.FirstOrDefault( t => GetWeaponData( t ) is { Thrown: null, FlameTable: null } w && IsUsable( w ) );
	}

	/// <summary>Those with a name of their own, or whose kind says all there is to say.</summary>
	static readonly Dictionary<string, string> Named = new( StringComparer.OrdinalIgnoreCase )
	{
		["zombie_ger"] = "Zombie (Honor Guard)", ["zombie_jp"] = "Zombie (Imperial Army)", ["zombie_dog"] = "Hellhound",
		["rus_commissar"] = "Commissar", ["rus_hero1"] = "Private Chernov", ["rus_sarge"] = "Sergeant Reznov",
		["usmc_polonsky"] = "Private Polonsky", ["usmc_roebuck"] = "Sergeant Roebuck", ["usmc_hero1"] = "Sergeant Sullivan",
		["raid_hero1"] = "Sergeant Sullivan (Raider)", ["raid_hero2"] = "Corporal Roebuck (Raider)",
		["officer_ansel"] = "Ansel", ["sshonor_officer"] = "Honor Guard Officer", ["wehr_officer"] = "Wehrmacht Officer", ["jap_officer"] = "Imperial Officer", ["makin_officer"] = "Imperial Officer",
	};

	private protected override (string Part, string Title)[] SoldierSides { get; } =
	[
		.. Named.Select( n => (n.Key, n.Value) ),
		("rus", "Red Army"), ("usmc", "Marine"), ("raid", "Marine Raider"), ("sshonor", "Honor Guard"), ("wehr", "Wehrmacht"),
		("jap_elite", "Imperial Marine"), ("jap_guard", "Imperial Guard"), ("jap", "Imperial Army"),
	];

	private protected override string SoldierTitle( SoldierData soldier, string part, string title )
	{
		if ( !soldier.Armed || Named.ContainsKey( part ) ) return title;
		if ( soldier.Name.Contains( "corpsman" ) ) return title + " Corpsman";
		var gun = GetWeaponData( SoldierWeapons( soldier )[0] );
		var role = soldier.Name.Contains( "radio" ) ? "Radioman" : gun.Class switch
		{
			WeaponClass.MachineGun => "Machine Gunner",
			WeaponClass.Smg => "Submachine Gunner",
			WeaponClass.Spread => "Shotgunner",
			_ => gun.Name.Contains( "scoped" ) ? "Sniper" : "Rifleman",
		};
		return $"{title}{(soldier.Name.Contains( "camo" ) ? " (Camouflaged)" : "")} {role}, {WeaponTitle( gun )}";
	}

	/// <summary>
	/// The dead have what the script gives them in the first round, and the dogs what they have in theirs. Soldiers are as
	/// in Call of Duty 4.
	/// </summary>
	internal override float HealthOf( SoldierData data ) => data.Zombie ? 150 : data.Dog && data.Undead ? 400 : base.HealthOf( data );

	internal override void Dress( GameObject root, SoldierData soldier )
	{
		if ( soldier.Undead ) root.AddComponent<WawDead>();
	}

	/// <summary>What is put on a thrown thing as it appears.</summary>
	internal override void Threw( IWGrenade thrown )
	{
		if ( thrown.WeaponName == WawMonkey.Weapon ) thrown.AddComponent<WawMonkey>().Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
	}

	// ---- what is left of them --------------------------------------------------------------------------

	const string Beheaded = "char_ger_honorgd_zomb_behead";

	internal static string WoundedLook( string look, Limb limb, bool headless ) =>
		$"{look}_without{(limb == Limb.None ? "" : "_" + limb.ToString().ToLowerInvariant())}{(headless ? "_head" : "")}";

	/// <summary>What flies off with a limb, and the bone it is at.</summary>
	internal static (string Wound, string Bone)[] Thrown( Limb limb ) => limb switch
	{
		Limb.RightArm => [("gibSpawn1", "j_elbow_ri")],
		Limb.LeftArm => [("gibSpawn2", "j_elbow_le")],
		Limb.RightLeg => [("gibSpawn3", "j_knee_ri")],
		Limb.LeftLeg => [("gibSpawn4", "j_knee_le")],
		Limb.BothLegs => [("gibSpawn4", "j_knee_le"), ("gibSpawn3", "j_knee_ri")],
		_ => [],
	};

	/// <summary>The torso and the legs there are without a limb, as get_limb_data has it.</summary>
	static (string Torso, string Legs) Left( Limb limb ) => limb switch
	{
		Limb.RightArm => ("torsoDmg2", "legDmg1"),
		Limb.LeftArm => ("torsoDmg3", "legDmg1"),
		Limb.RightLeg => ("torsoDmg1", "legDmg2"),
		Limb.LeftLeg => ("torsoDmg1", "legDmg3"),
		Limb.BothLegs => ("torsoDmg1", "legDmg4"),
		_ => ("torsoDmg4", "legDmg1"),
	};

	/// <summary>A model by its name, or the first of a list of them by the list's.</summary>
	internal string OneOf( string name ) => name is null ? null : Listed( name ) is [var first, ..] ? first : Has( XAssetType.XModel, name ) ? name : null;

	private protected override void MountWounds( MountContext context, CharacterData look )
	{
		if ( look.Wounds is not { } wounds ) return;
		bool dead = look.Name.Contains( "zombie", StringComparison.OrdinalIgnoreCase );
		foreach ( var limb in Enum.GetValues<Limb>() )
			foreach ( bool headless in dead ? new[] { false, true } : [false] )
			{
				if ( limb == Limb.None && !headless ) continue;
				var parts = look.Parts.ToList();
				string body = look.Body;
				if ( limb != Limb.None )
				{
					var (torso, legs) = Left( limb );
					if ( OneOf( wounds.GetValueOrDefault( torso ) ) is not { } above || OneOf( wounds.GetValueOrDefault( legs ) ) is not { } below ) continue;
					body = above;
					parts.Insert( 0, below );
					// the honor guards' gear has a strap round the left shin, which would be left in the air
					if ( limb is Limb.LeftLeg or Limb.BothLegs ) parts.RemoveAll( p => p.StartsWith( "char_ger_honorgd_gear" ) );
				}
				if ( headless )
				{
					if ( !Has( XAssetType.XModel, Beheaded ) ) continue;
					parts.RemoveAll( p => p.Contains( "head", StringComparison.OrdinalIgnoreCase ) || p == look.Hat );
					parts.Add( Beheaded );
				}
				var left = new CharacterData { Name = WoundedLook( look.Name, limb, headless ), Body = body, Voice = look.Voice, Hat = headless ? null : look.Hat, Parts = parts };
				AddLook( left );
				context.Add( ResourceType.Model, CharacterPath( left.Name ), new CharacterLoader( left.Name ) { Flags = ResourceFlags.DeveloperOnly } );
			}
	}
}
