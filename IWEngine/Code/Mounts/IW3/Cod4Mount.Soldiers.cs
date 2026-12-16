using IWEngine.Formats;

namespace IWEngine.IW3;

// What Call of Duty 4's soldiers are called and fight with.
public sealed partial class Cod4Mount
{
	internal override string EnemyVoice => "arab";

	/// <summary>Passengers, the dead, the wounded, and those seen only from the air.</summary>
	private protected override string[] Extras { get; } =
		["_ac130_", "_coup_", "_dead_", "_dmg", "_gimp", "_vip", "_jeepride", "civilian_", "_at_rpg7", "_stinger", "_silencer", "_nvg", "_maskup", "_no_helmet", "_ghillie_sniper"];

	internal override string UsableWeapon( string name )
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

	private protected override (string Part, string Title)[] SoldierSides { get; } =
	[
		("hero_price", "Captain Price"), ("hero_gaz", "Gaz"), ("hero_mark", "Griggs"), ("hero_kamarov", "Sergeant Kamarov"), ("hero_vasquez", "Lieutenant Vasquez"),
		("nvg_marine", "Marine (Night)"), ("marine_woodland", "Marine (Woodland)"), ("marine", "Marine"), ("blackkit", "SAS (Black Kit)"), ("sas_woodland", "SAS"),
		("ally_russian", "Loyalist"), ("enemy_arab", "OpFor"), ("enemy_merc", "Ultranationalist Elite"), ("enemy_opforce", "Ultranationalist"),
		("pilot_velinda", "Pilot Pelayo"), ("pilot_zach", "Pilot"), ("sonofzakhaev", "Victor Zakhaev"), ("al_asad", "Khaled Al-Asad"), ("zakhaev", "Imran Zakhaev"),
	];

	private protected override string SoldierTitle( SoldierData soldier, string part, string title )
	{
		if ( part.StartsWith( "hero" ) )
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
		return role is null ? title : $"{title} {role}, {WeaponTitle( GetWeaponData( SoldierWeapons( soldier )[0] ) )}";
	}
}
