using IWEngine.Formats;

namespace IWEngine.IW3;

// Which of Call of Duty 4's weapons are offered, and what they and their ammunition are called.
public sealed partial class Cod4Mount
{
	/// <summary>Multiplayer's other weapons of the kind are for calling things in and for its objectives.</summary>
	private protected override HashSet<string> Throwables { get; } = new( StringComparer.OrdinalIgnoreCase )
	{
		"frag_grenade_mp", "smoke_grenade_mp", "flash_grenade_mp", "concussion_grenade_mp", "c4_mp", "claymore_mp",
	};

	/// <summary>The rest of the kind are what aircraft fire, guided ones, and copies for moments of the campaign.</summary>
	private protected override HashSet<string> Launchers { get; } = new( StringComparer.OrdinalIgnoreCase ) { "rpg_mp", "at4" };

	/// <summary>The campaign's weapons leave their hands to the level; its launcher gets the ones multiplayer's weapons have.</summary>
	internal override string HandsOf( WeaponData w ) => w.HandModel ?? (Launchers.Contains( w.Name ?? "" ) ? "viewmodel_base_viewhands" : null);

	/// <summary>Where the campaign and multiplayer both have a weapon, multiplayer's is offered.</summary>
	internal override bool IsUsable( WeaponData w ) =>
		StreakOf( w.Name ) is { } streak ? Shows( w ) && Has( XAssetType.Material, streak.Icon ) :
		base.IsUsable( w ) && (w.Name.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) || GetWeaponData( w.Name + "_mp" ) is null);

	/// <summary>Variants share their gun's name, and are told apart by what they have on them.</summary>
	private protected override string WeaponTitle( WeaponData data )
	{
		var title = base.WeaponTitle( data );
		var name = data.Name.EndsWith( "_mp", StringComparison.OrdinalIgnoreCase ) ? data.Name[..^3] : data.Name;
		// one with no name of its own is called what the game's files call it, which says it already
		if ( title == data.Name.Replace( '_', ' ' ).ToUpperInvariant() ) return title;
		foreach ( var (suffix, label) in new[] { ("_acog", "ACOG"), ("_reflex", "Red Dot"), ("_silencer", "Silenced"), ("_grip", "Grip"), ("_gl", "Grenade Launcher") } )
			if ( name.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) && !title.Contains( label, StringComparison.OrdinalIgnoreCase ) ) return $"{title} ({label})";
		return title;
	}

	private protected override void MountAmmo( MountContext context, Dictionary<string, List<WeaponData>> kinds )
	{
		foreach ( var (ident, users) in kinds )
		{
			if ( AmmoModel( users ) is not { } model ) continue;
			int clip = users.Max( w => w.ClipSize );
			var pickup = new AmmoPickupLoader( AmmoTitle( users ), users[0].AmmoName, model, users[0].Launched is null ? clip * 2 : 2 );
			pickup.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/items/ammo_{ident}.prefab", pickup );
		}
	}

	/// <summary>What ammunition lies about as: the grenade or rocket itself, or a box of bullets.</summary>
	string AmmoModel( List<WeaponData> users ) =>
		((string[])[users[0].Launched?.Model, users[0].Launched is null ? "bc_ammo_box_762" : null, users.Select( w => w.ClipModel ).FirstOrDefault( m => m is not null ), "weapon_ak47_clip"])
			.FirstOrDefault( m => m is not null && Has( XAssetType.XModel, m ) );

	/// <summary>What to call ammunition: the guns that take it, since the game's own names for it are calibres.</summary>
	string AmmoTitle( List<WeaponData> users )
	{
		if ( users[0].Launched is { } launched )
			return launched.Flight is { Rocket: true } ? WeaponTitle( users[0] ) + " Rockets"
				: users[0].AmmoName.Equals( "vog-25", StringComparison.OrdinalIgnoreCase ) ? "Launcher Grenades (AK-47)" : $"Launcher Grenades ({users[0].AmmoName.ToUpperInvariant()})";
		// a gun's variants are named after it with what they have on them after
		var guns = users.Select( w => WeaponTitle( w ).Split( " (" )[0] ).OrderBy( t => t.Length ).DistinctBy( t => t.Split( ' ' )[0] ).ToList();
		return string.Join( ", ", guns ) + " Ammo";
	}
}
