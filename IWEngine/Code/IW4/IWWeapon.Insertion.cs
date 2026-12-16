using IWEngine.IW4;

namespace IWEngine;

/// <summary>
/// The tactical insertion in the hand: it is lit for as long as its trigger is held, as a grenade's pin is out, and letting
/// go sets it down. The game has it nowhere near where it is thrown, but where its owner last stood on firm ground.
/// </summary>
public sealed partial class IWWeapon
{
	internal bool IsInsertion => Mw2Insertion.Weapon.Equals( WeaponName, StringComparison.OrdinalIgnoreCase );

	// the last place its owner could come back to
	Vector3? _stood;
	TimeUntil _nextStand;

	void WatchFooting( PlayerController player )
	{
		if ( !_nextStand ) return;
		_nextStand = 0.05f;
		if ( Mw2Insertion.CanStand( player ) ) _stood = player.WorldPosition;
	}

	void SetDown( PlayerController player )
	{
		if ( _stood is { } stood ) HostSetDown( stood, player.EyeAngles.yaw );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void HostSetDown( Vector3 stood, float yaw )
	{
		// they may have jumped or fallen since, but not gone to the other end of the level
		const float furthest = 4096;
		if ( !IsInsertion || Holder is not { } holder || stood.Distance( holder.GameObject.WorldPosition ) > furthest || !TakePrimaryAmmo() ) return;
		Mw2Insertion.Set( Scene, holder.GameObject, stood, yaw );
	}
}
