using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// Launchers, and the grenade launcher or shotgun under a rifle's barrel. The game has that as a weapon of its own that
/// cannot be had or chosen by itself: a key changes the rifle to it and back, with its own rounds, reserve, animations and
/// cross hair. Here it is a second mode of the rifle. Whichever mode is on is what the engine sees, and the other's rounds wait by.
/// </summary>
public sealed partial class IWWeapon
{
	[ConVar( "cod4.key_altweapon", ConVarFlags.Saved, Help = "Key that changes a Call of Duty rifle to the grenade launcher or shotgun under its barrel and back" )]
	public static string AltWeaponKey { get; set; } = "Y";

	/// <summary>Whether the weapon is in its other mode.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnModeChanged ) )] public bool AltMode { get; set; }
	/// <summary>The rounds in the mode that is not on, or less than none before the weapon was ever picked up.</summary>
	[Sync( SyncFlags.FromHost )] public int OtherClip { get; set; } = -1;

	WeaponInfo _altInfo;
	WeaponInfo MainInfo => _info ??= ContentMount?.GetWeaponInfo( WeaponName );
	WeaponInfo AltInfo => _altInfo ??= MainInfo is { } main && ContentMount is { } mount ? mount.GetWeaponInfo( mount.UnderBarrel( main.Data )?.Name ) : null;

	// the mode the settings were last made for
	bool _fitted;
	// just changed over, so it comes up as that does
	bool _changing;
	// a launcher fired from the shoulder, waiting for its sights to come up
	bool _sightsAsked;
	TimeSince _autoReloaded = 10;

	internal bool Changing => _changing;
	bool Launches => Streak is null && Info?.Data.Launched is not null;

	/// <summary>The rounds a weapon comes with besides those in it. Modern Warfare 2 counts a launcher's one round among them.</summary>
	int Reserve( WeaponData w ) => Math.Max( 0, w.StartAmmo - (w.Launched is not null && ContentMount.Engine >= 4 ? w.ClipSize : 0) );

	BaseAmmoResource AmmoOf( WeaponInfo info ) => GameResource.Load<BaseAmmoResource>( ContentMount.ResourcePath( IWGameMount.AmmoPath( ContentMount.AmmoName( info.Data ) ), "" ) );

	void OnModeChanged( bool before, bool now ) => FitMode();

	/// <summary>Gives the weapon the settings of the mode it is in.</summary>
	void FitMode()
	{
		if ( _fitted == AltMode || Info is not { } info ) return;
		_fitted = AltMode;
		Fit( info );
	}

	void SetMode( bool alt )
	{
		if ( AltMode == alt || AltInfo is null ) return;
		(Clip1, OtherClip) = (OtherClip, Clip1);
		AltMode = alt;
		FitMode();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void HostSetMode( bool alt )
	{
		if ( IsReloading ) CancelReload();
		SetMode( alt );
	}

	/// <summary>Both modes are loaded when the weapon is first picked up, and the launcher has its rounds in reserve.</summary>
	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		SetMode( false );
		base.OnAdded( inventory );
		if ( OtherClip >= 0 || AltInfo is not { } alt ) return;
		OtherClip = alt.Data.ClipSize;
		if ( AmmoOf( alt ) is { } ammo && !inventory.HasAmmo( ammo ) ) inventory.GiveAmmo( ammo, Reserve( alt.Data ) );
	}

	/// <summary>Another of a rifle already carried gives up its rounds, which are the rifle's whichever mode that one is in.</summary>
	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		var held = inventory.Items.OfType<IWWeapon>().FirstOrDefault( w => w != this && w.AltMode && w.WeaponName == WeaponName && w.GameIdent == GameIdent );
		if ( held is null || MainInfo is not { } main || AmmoOf( main ) is not { } ammo ) return base.OnAdding( inventory );
		if ( inventory.GiveAmmo( ammo, Clip1 < 0 ? main.Data.ClipSize : Clip1 ) > 0 ) GameObject.Destroy();
		return false;
	}

	bool OtherHasAmmo => AltInfo is { } alt && MainInfo is { } main && (OtherClip > 0 || GetReserveAmmo( AmmoOf( AltMode ? main : alt ) ) > 0);

	/// <summary>
	/// Changes the weapon to its other mode. As in the game a reload is given up for it, a shot or the knife is not, and it
	/// comes up with an animation of its own over the time the mode it goes to has for that.
	/// </summary>
	void ChangeMode()
	{
		if ( Busy || NextPrimaryFire > 0 || _burstLeft > 0 || AltInfo is null ) return;
		_sightsAsked = false;
		HandSound( "alt_switch" );
		SetMode( !AltMode );
		if ( !Networking.IsHost ) HostSetMode( AltMode );
		else if ( IsReloading ) CancelReload();

		var data = Info.Data;
		float time = data.AltRaiseTime > 0 ? data.AltRaiseTime : data.RaiseTime;
		// opened by half, where drawing it afresh opens it all the way
		_spread = MathF.Max( _spread, 0.5f );
		_sprintBroken = true;
		_drawn = _handsFree = time;
		_knifing = false;
		SetNextFire( time );
		_changing = true;
		DestroyViewModel();
		CreateViewModel();
		_changing = false;
	}

	/// <summary>Looks after the other mode: its key, a launcher's one round going in by itself, and the rifle back when there are none left.</summary>
	void WorkLauncher()
	{
		if ( KeyPressed( AltWeaponKey ) ) ChangeMode();
		if ( IsReloading || Busy || Clip1 > 0 || NextPrimaryFire > 0 ) return;
		if ( Ammo1 > 0 )
		{
			if ( !Launches ) return;
			if ( _autoReloaded < 0.3f || !CanReload() ) return;
			_autoReloaded = 0;
			Reload();
		}
		else if ( AltMode && OtherHasAmmo && Input.Pressed( "attack1" ) ) ChangeMode();
	}

	/// <summary>It goes back to being a rifle once it is put away, but not for a grenade thrown with it out.</summary>
	void LeaveLauncher()
	{
		_sightsAsked = false;
		if ( IsProxy || !AltMode || _toThrow is not null || _awayForGrenade ) return;
		SetMode( false );
		if ( !Networking.IsHost ) HostSetMode( false );
	}

	/// <summary>A rocket waits for the sights: the trigger raises them, and holds them up until it is gone.</summary>
	bool AsksToLaunch( bool pulled )
	{
		if ( !Launches || !Info.Data.AimToFire ) return pulled;
		if ( !HasPrimaryAmmo() || IsReloading || Busy ) { _sightsAsked = false; return pulled; }
		if ( pulled ) _sightsAsked = true;
		return _sightsAsked && Aim >= 1;
	}

	/// <summary>
	/// The game's Weapon_GrenadeLauncher_Fire and Weapon_RocketLauncher_Fire. A grenade goes just where the shooter looks
	/// with a little lift, and with as much of the shooter's own movement as goes the same way. A rocket strays as a bullet
	/// does, and pushes back.
	/// </summary>
	void Launch( WeaponInfo info )
	{
		if ( IsHeld && !TakePrimaryAmmo() ) return;
		_sightsAsked = false;
		var launched = info.Data.Launched;
		var player = Holder as PlayerController;
		var aim = AimRay;
		Vector3 velocity;
		if ( launched.Flight.Rocket )
		{
			var way = Stray( aim.Forward, CurrentSpread.x / 2 );
			velocity = way * launched.Speed;
			const float push = 64;
			if ( player.IsValid() && player.Body.IsValid() ) player.Body.Velocity -= aim.Forward * push;
		}
		else
		{
			velocity = aim.Forward * launched.Speed + Vector3.Up * launched.SpeedUp;
			if ( player.IsValid() ) velocity += velocity.Normal * player.Velocity.Dot( velocity.Normal );
		}

		TimeSinceShoot = 0;
		OpenSpreadForShot( info.Data );
		ShootEffects();
		HostLaunch( aim.Position, velocity, AltMode );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void HostLaunch( Vector3 position, Vector3 velocity, bool alt )
	{
		if ( (alt ? AltInfo : MainInfo) is not { Data.Launched: { } launched } info || Holder is not { } holder ) return;
		var body = holder.GameObject;
		if ( position.Distance( body.WorldPosition ) > 256 ) position = AimRay.Position;
		velocity = velocity.ClampLength( launched.Speed + launched.SpeedUp + 2000 );
		IWGrenade.Fire( Scene, GameIdent, info, body, position, velocity );
	}
}
