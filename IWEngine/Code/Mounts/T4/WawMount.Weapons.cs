using IWEngine.Formats;

namespace IWEngine.T4;

// Which of World at War's weapons are offered, and what they and their ammunition are called.
public sealed partial class WawMount
{
	const string Multiplayer = "_mp";

	/// <summary>Multiplayer's, and those of zombies that it has not. The rest are for scripts: bottles, radios and what blows up.</summary>
	private protected override HashSet<string> Throwables { get; } = new( StringComparer.OrdinalIgnoreCase )
	{
		"frag_grenade_mp", "sticky_grenade_mp", "m8_white_smoke_mp", "tabun_gas_mp", "signal_flare_mp", "molotov_mp", "satchel_charge_mp", "mine_bouncing_betty_mp",
		"fraggrenade", "stielhandgranate", "molotov", "mine_bouncing_betty", "zombie_cymbal_monkey",
	};

	/// <summary>Zombies has pistols that fire bolts and rounds that blow up, which are launchers to the game.</summary>
	private protected override HashSet<string> Launchers { get; } = new( StringComparer.OrdinalIgnoreCase )
	{
		"bazooka_mp", "panzerschrek_zombie", "panzerschrek_zombie_upgraded", "ray_gun", "ray_gun_upgraded", "tesla_gun", "tesla_gun_upgraded", "zombie_colt_upgraded",
	};

	/// <summary>Which hands hold a weapon is for each level to say. These are the ones multiplayer and zombies share.</summary>
	internal override string HandsOf( WeaponData w ) => "viewmodel_usa_marine_arms";

	static bool IsMultiplayer( WeaponData w ) => w.Name.EndsWith( Multiplayer, StringComparison.OrdinalIgnoreCase );

	/// <summary>Multiplayer's weapons, but for the twins that only differ in standing on a bipod, and those that zombies sells.</summary>
	/// <summary>Cracking one's knuckles is done with nothing in them, which the game has a model for too.</summary>
	internal override string HeldModel( WeaponData w ) => base.HeldModel( w ) is { Length: > 0 } held ? held : w.GunModel;

	internal override bool IsUsable( WeaponData w ) => WawPerks.IsGesture( w.Name ?? "" ) ? Has( XAssetType.XModel, w.GunModel ) :
		(base.IsUsable( w ) || w.FlameTable is not null && IsMultiplayer( w )) && (IsMultiplayer( w ) ? !w.Name.EndsWith( "_bipod_mp", StringComparison.OrdinalIgnoreCase ) : _prices.ContainsKey( w.Name ) || Throwables.Contains( w.Name ));

	/// <summary>
	/// The first zombies levels sell the campaign's weapons, which do as much as the ones made for the later levels. Those
	/// are there for the levels, and the ones made for zombies are to choose.
	/// </summary>
	private protected override bool IsOffered( WeaponData w ) => !WawPerks.IsGesture( w.Name ) && (
		IsMultiplayer( w ) || w.Name.Contains( "zombie", StringComparison.OrdinalIgnoreCase ) || w.Name is "stielhandgranate" || Launchers.Contains( w.Name ));

	internal override void WentOff( Scene scene, WeaponData weapon, GameObject thrower, Vector3 origin, GameObject struck )
	{
		var name = weapon.Name.ToLowerInvariant();
		if ( name.StartsWith( "tesla_gun" ) ) WawTesla.Begin( scene, thrower, origin, struck, weapon.Launched?.Radius ?? 0 );
		else if ( name is "tabun_gas_mp" or "signal_flare_mp" ) WawCloud.Begin( scene, origin, name is "signal_flare_mp" );
	}

	private protected override bool NamesWeapon( string entry ) =>
		base.NamesWeapon( entry ) || entry.StartsWith( "PATCH_", StringComparison.Ordinal ) || entry.StartsWith( "PERKS_", StringComparison.Ordinal );

	static readonly (string Suffix, string Label)[] Fittings =
	[
		("_aperture", "Aperture Sight"), ("_telescopic", "Telescopic Sight"), ("_silenced", "Suppressor"), ("_flash", "Flash Hider"), ("_bayonet", "Bayonet"),
		("_bigammo", "Big Magazine"), ("_grip", "Grip"), ("_sawoff", "Sawed-Off"), ("_gl", "Rifle Grenade"), ("_scoped", "Sniper Scope"),
		("_gl_zombie", "Rifle Grenade"), ("_scoped_zombie", "Sniper Scope"), ("_bayonet_zombie", "Sniper Scope, Bayonet"), ("_sawed_grip", "Sawed-Off"),
	];

	/// <summary>Variants share their gun's name, and are told apart by what they have on them, and zombies' by being zombies'.</summary>
	private protected override string WeaponTitle( WeaponData data )
	{
		if ( WawPerks.GestureTitle( data.Name ) is { } gesture ) return gesture;
		var title = data.Name.ToLowerInvariant() switch
		{
			"ray_gun" => "Ray Gun",
			"zombie_cymbal_monkey" => "Monkey Bomb",
			"satchel_charge_mp" => "Satchel Charge",
			_ => base.WeaponTitle( data ).Trim(),
		};
		bool multiplayer = IsMultiplayer( data );
		var name = multiplayer ? data.Name[..^Multiplayer.Length] : data.Name;
		foreach ( var (suffix, label) in Fittings )
			if ( name.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) ) return $"{title} ({label}{(multiplayer ? "" : ", Zombies")})";
		// what Pack-a-Punch gives has names of its own, and some things are only ever in zombies
		bool own = multiplayer || data.DisplayName?.StartsWith( "PATCH_", StringComparison.Ordinal ) == true || data.Name is "ray_gun" or "zombie_cymbal_monkey" or "stielhandgranate";
		return own ? title : title + " (Zombies)";
	}

	private protected override void MountAmmo( MountContext context, Dictionary<string, List<WeaponData>> kinds )
	{
		foreach ( var (ident, all) in kinds )
		{
			// a kind nothing to choose takes is not to choose either
			var users = all.Where( w => IsOffered( w ) || w.Inventory == WeaponInventory.AltMode ).ToList();
			if ( users.Count == 0 || AmmoModel( users ) is not { } model ) continue;
			int clip = users.Max( w => w.ClipSize );
			var pickup = new AmmoPickupLoader( AmmoTitle( users ), users[0].AmmoName, model, users[0].Launched is null ? clip * 2 : Math.Max( 2, clip ) );
			pickup.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/items/ammo_{ident}.prefab", pickup );
		}
	}

	/// <summary>What ammunition lies about as: the rocket or rifle grenade itself, the gun's magazine, or the can zombies drop.</summary>
	string AmmoModel( List<WeaponData> users ) =>
		new[] { users[0].Launched?.Model is "tag_flash" ? null : users[0].Launched?.Model }.Concat( users.Select( w => w.ClipModel ) ).Append( "zombie_ammocan" )
			.FirstOrDefault( m => m is not null && Has( XAssetType.XModel, m ) );

	string AmmoTitle( List<WeaponData> users )
	{
		var guns = users.Select( w => WeaponTitle( w ).Split( " (" )[0] ).Distinct().OrderBy( t => t.Length ).ToList();
		if ( users[0].Launched is { Flight.Rocket: false } ) return $"Rifle Grenades ({users[0].AmmoName.Split( '_' )[^1].ToTitleCase()})";
		if ( users[0] is { Launched: not null, Class: WeaponClass.RocketLauncher } ) return guns[0] + " Rockets";
		return string.Join( ", ", guns.Take( 2 ) ) + " Ammo";
	}
}
