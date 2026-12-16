using IW4.Formats;

namespace IW4;

/// <summary>
/// The game's keys for grenades, which throw one with another weapon out (PM_Weapon_CheckForOffHand): the weapon is put
/// away quickly, the grenade is held for as long as the key is and thrown when it is let go, and the weapon comes back.
/// </summary>
public sealed partial class Mw2Weapon
{
	[ConVar( "mw2.key_frag", ConVarFlags.Saved, Help = "Key that throws a frag or semtex grenade with a Modern Warfare 2 weapon out" )]
	public static string FragKey { get; set; } = "MOUSE3";

	[ConVar( "mw2.key_special", ConVarFlags.Saved, Help = "Key that throws a smoke, stun or flash grenade with a Modern Warfare 2 weapon out" )]
	public static string SpecialKey { get; set; } = "J";

	// the special grenade last had in hand, which is the one its key throws while there are any
	static string _special;
	// and the same of frags and semtex
	static string _lethal;

	// for a weapon being put away: the grenade that is to be thrown, and when the hands are free for it
	Mw2Weapon _toThrow;
	TimeUntil _putAway;
	// for a grenade: the key that threw it, and the weapon that comes back after it
	string _offhandKey;
	Mw2Weapon _backTo;
	// being put away only for that
	bool _awayForGrenade;

	/// <summary>For a grenade, whether it is out only to be thrown by its key.</summary>
	internal bool OffhandThrow => _backTo.IsValid();
	/// <summary>Whether the weapon is coming back after a grenade, which it does quicker than when it is first drawn.</summary>
	internal bool TakenBack { get; private set; }

	/// <summary>Looks for the keys and puts the weapon away for a grenade. Returns whether that has the hands.</summary>
	bool WorkOffhand( WeaponInfo info )
	{
		if ( OffhandThrow ) return true;
		if ( _toThrow is not null )
		{
			if ( _putAway > 0 ) return true;
			var grenade = _toThrow;
			_toThrow = null;
			if ( !grenade.IsValid() || Inventory is not { } inventory || grenade.Inventory != inventory ) return false;
			(grenade._backTo, grenade._offhandKey) = (this, _offhandKey);
			_awayForGrenade = true;
			inventory.Switch( grenade );
			_awayForGrenade = false;
			if ( inventory.ActiveItem == grenade )
			{
				// this was still at work when it was put away: nothing more from it this frame
				SetNextFire( 0.1f );
				return true;
			}
			grenade._backTo = null;
			ViewModel?.GetComponent<Mw2WeaponView>()?.Idle();
			return false;
		}

		bool frag = KeyPressed( FragKey );
		if ( !frag && !KeyPressed( SpecialKey ) || Busy ) return false;
		if ( OffhandFor( frag ) is not { } found || found == this ) return false;
		if ( IsReloading ) CancelReload();
		_burstLeft = 0;
		_toThrow = found;
		_offhandKey = (frag ? FragKey : SpecialKey).Trim();
		float time = info.Durations.ContainsKey( "quick_drop" ) ? info.Data.QuickDropTime : 0;
		_putAway = time;
		TakeHands( "quick_drop", time + 0.1f );
		return true;
	}

	/// <summary>What a key throws: of the frags and semtex carried, or of the special grenades, the one last in hand, or else any there is.</summary>
	Mw2Weapon OffhandFor( bool frag ) => Inventory?.Items.OfType<Mw2Weapon>()
		.Where( w => w.IsGrenade && w.HasPrimaryAmmo() && w.Info.Data.IsSpecial != frag )
		.OrderByDescending( w => w.WeaponName == (frag ? _lethal : _special) ).FirstOrDefault();

	void BackToWeapon()
	{
		var back = _backTo;
		_backTo = null;
		if ( !back.IsValid() || Inventory is not { } inventory || back.Inventory != inventory ) return;
		back.TakenBack = true;
		inventory.Switch( back );
		if ( inventory.ActiveItem != back ) back.TakenBack = false;
	}

	/// <summary>No waiting to be drawn for a grenade its key throws, and less for the weapon that comes back.</summary>
	void QuickEquip()
	{
		if ( Info is not { } info ) return;
		if ( IsGrenade && info.Data.IsSpecial && !IsProxy ) _special = WeaponName;
		else if ( IsGrenade && !IsProxy ) _lethal = WeaponName;
		if ( !OffhandThrow && !TakenBack ) return;
		_drawn = OffhandThrow ? 0 : info.Data.QuickRaiseTime;
		SetNextFire( _drawn );
		TakenBack = false;
	}

	void StopOffhand()
	{
		_toThrow = null;
		_backTo = null;
	}
}
