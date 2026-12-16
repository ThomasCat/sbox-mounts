using IWEngine.IW4;

namespace IWEngine;

// What a Modern Warfare 2 weapon gets out of a scavenger pack.
public sealed partial class IWWeapon
{
	/// <summary>
	/// Adds what the game's script adds: a magazine's worth of rounds for a gun or a launcher and as much again for what is
	/// under its barrel, each by its own size, and one more of what is thrown. False if it takes nothing. On the host.
	/// </summary>
	internal bool Scavenge()
	{
		if ( GameIdent != Mw2Mount.GameIdent || Streak is not null || ContentMount is null || Inventory is not { } inventory ) return false;
		int given = 0;
		foreach ( var info in (WeaponInfo[])[MainInfo, AltInfo] )
			if ( info is not null && AmmoOf( info ) is { } ammo )
				given += inventory.GiveAmmo( ammo, info.Data.Thrown is null ? Math.Max( 1, info.Data.ClipSize ) : 1 );
		return given > 0;
	}
}
