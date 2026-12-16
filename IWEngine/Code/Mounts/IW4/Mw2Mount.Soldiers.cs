using IWEngine.Formats;

namespace IWEngine.IW4;

// What Modern Warfare 2's soldiers are called and fight with.
public sealed partial class Mw2Mount
{
	internal override string EnemyVoice => "russian";

	/// <summary>
	/// Passengers, the wounded, and those seen only from far off. Those with a shield or a rocket launcher fight in ways that
	/// are not here.
	/// </summary>
	private protected override string[] Extras { get; } =
	[
		"civilian_", "media_", "_vip_", "_drone", "_dmg", "_wounded", "_beaten", "_driver", "_grabteam_", "_translator", "_trainee", "_casual", "_welder", "_sitter",
		"_trailer", "_unarmed", "_no_gun", "_no_goggle", "_dive", "_zodiac", "_faust", "_riot", "_rpg", "_at4", "team3_", "mod_gal_",
	];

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

	/// <summary>Multiplayer's gun of the same kind, with one thing fitted to it at most, or the campaign's own.</summary>
	internal override string UsableWeapon( string name )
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

	/// <summary>
	/// Multiplayer's guns say nothing of how a computer's soldier does with them. The campaign's do: the one of the same name,
	/// or failing that any of that gun.
	/// </summary>
	internal override WeaponData SoldierNumbers( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		static bool Known( WeaponData w ) => w is { Kind: WeaponKind.Bullet } && w.AccuracyGraphs[1] is not null;
		var plain = name.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) ? name[..^3] : name;
		if ( GetWeaponData( plain ) is { } same && Known( same ) ) return same;
		var gun = plain.Split( '_' )[0] is var first && first == "mp5k" ? "mp5" : first;
		return _weaponData.Values.Where( w => Known( w ) && w.Name?.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) == false && w.Name.Split( '_' )[0].Equals( gun, StringComparison.OrdinalIgnoreCase ) )
			.OrderBy( w => w.Name.Length ).ThenBy( w => w.Name, StringComparer.Ordinal ).FirstOrDefault();
	}

	private protected override (string Part, string Title)[] SoldierSides { get; } =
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

	private protected override string SoldierTitle( SoldierData soldier, string part, string title )
	{
		if ( SoldierWeapons( soldier ) is not [var weapon, ..] || GetWeaponData( weapon ) is not { } data ) return title;
		if ( part.StartsWith( "hero" ) || part.StartsWith( "jugg" ) || title.Contains( "Pilot" ) || title.Contains( "Sniper" ) || title.Contains( "Shepherd" ) ) return title;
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
