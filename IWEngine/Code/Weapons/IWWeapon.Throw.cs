using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// Throwing grenades and setting explosives. As in the game the pin is out and the arm back for as long as the trigger is
/// held, and it is thrown when let go. C4 is thrown with the second trigger and set off with the first.
/// </summary>
public sealed partial class IWWeapon
{
	enum ThrowStage { None, Hold, Throw, Detonate }

	ThrowStage _throw;
	TimeSince _throwBegan;
	// pressed, and not yet let go or answered
	bool _throwAsked, _detonateAsked;
	// whether this stage's moment has come and gone: it has left the hand, or the signal has been sent
	bool _throwDone;
	// the last there is, and what is left of its fuse
	bool _throwLast;
	float _fuseLeft;
	// since the next one began to come up into view
	TimeSince _raised = 10;

	/// <summary>Whether a throw is under way, whose animation stays at its end until it is over.</summary>
	internal bool Throwing => _throw != ThrowStage.None;

	/// <summary>Nothing left to fire or to throw.</summary>
	internal bool Spent => Info?.Data.Thrown is null ? Clip1 == 0 : !HasPrimaryAmmo();

	bool IsGrenade => Info?.Data.IsGrenade == true;

	/// <summary>The detonator is worth having out for as long as there are charges to set off.</summary>
	public override bool ShouldAvoid => base.ShouldAvoid && !OtherHasAmmo
		&& !(Info?.Data.Thrown is { HasDetonator: true } && Holder is { } holder && IWGrenade.Charges( Scene, holder.GameObject, WeaponName ).Any());

	void SetupThrown( WeaponData data )
	{
		UsesClips = false;
		StartingAmmo = Math.Max( 1, Math.Max( data.MaxAmmo, data.StartAmmo ) );
		PrimaryAutomatic = false;
		PrimaryDelay = Math.Max( 0.05f, data.Thrown.Time );
		DeployTime = data.RaiseTime > 0 ? data.RaiseTime : data.QuickRaiseTime;
	}

	/// <summary>Grenades have no animation for being taken out, and are brought up into view from below it.</summary>
	float Lowered
	{
		get
		{
			const float depth = 14;
			if ( !IsGrenade || Throwing || OffhandThrow ) return 0;
			if ( Spent ) return depth * 2;
			float time = MathF.Max( Info.Data.QuickRaiseTime, 0.1f );
			float left = MathF.Max( _drawn / time, 1 - _raised / time );
			return depth * Smooth( Math.Clamp( left, 0, 1 ) );
		}
	}

	void WorkThrow( PlayerController player, WeaponInfo info, ThrowData thrown )
	{
		if ( IsInsertion ) WatchFooting( player );
		var button = thrown.HasDetonator ? "attack2" : "attack1";
		if ( Input.Pressed( button ) ) _throwAsked = true;
		else if ( !Input.Down( button ) ) _throwAsked = false;
		if ( thrown.HasDetonator && Input.Pressed( "attack1" ) ) _detonateAsked = true;
		else if ( !Input.Down( "attack1" ) ) _detonateAsked = false;

		// thrown by its key with another weapon out, it is for that key to hold it and let it go
		bool offhand = OffhandThrow;
		if ( offhand ) (_throwAsked, _detonateAsked) = (_throw == ThrowStage.None, false);
		bool held = offhand ? Input.Keyboard.Down( _offhandKey ) : Input.Down( button );

		var view = ViewModel?.GetComponent<IWWeaponView>();
		float now = _throwBegan;
		switch ( _throw )
		{
			case ThrowStage.None:
				if ( _handsFree > 0 || NextPrimaryFire > 0 || _drawn > 0 || !_sprintRecovered ) return;
				if ( _detonateAsked )
				{
					_detonateAsked = false;
					Begin( ThrowStage.Detonate );
					view?.Play( "detonate" );
					HandSound( "detonate" );
				}
				else if ( _throwAsked && HasPrimaryAmmo() )
				{
					_throwAsked = false;
					Begin( ThrowStage.Hold );
					_fuseLeft = thrown.Fuse;
					view?.Play( "hold_fire" );
					HandSound( "pin" );
				}
				else if ( offhand ) BackToWeapon();
				return;

			case ThrowStage.Hold:
				if ( Cook( player, thrown ) || now < thrown.HoldTime || held ) return;
				_throwLast = UsesAmmo && Ammo1 <= 1;
				Begin( ThrowStage.Throw );
				if ( !(_throwLast && view?.Play( "fire_last" ) == true) ) view?.Play( "fire" );
				PostWeaponEvent( WeaponEvents.Attack );
				return;

			case ThrowStage.Throw:
				if ( !_throwDone )
				{
					if ( Cook( player, thrown ) || now < thrown.Delay ) return;
					_throwDone = true;
					HandSound( "fire" );
					if ( IsInsertion ) SetDown( player );
					else HostThrow( player.EyeTransform.Position, ThrowVelocity( player, thrown ), _fuseLeft );
				}
				if ( now >= thrown.Time ) Finish();
				return;

			case ThrowStage.Detonate:
				if ( !_throwDone && now >= thrown.DetonateDelay )
				{
					_throwDone = true;
					HostDetonate();
				}
				if ( now >= thrown.DetonateTime ) Finish();
				return;
		}
	}

	void Begin( ThrowStage stage )
	{
		_throw = stage;
		_throwBegan = 0;
		_throwDone = false;
		_sprintBroken = true;
	}

	/// <summary>Over: the next comes up, or with none left another weapon does.</summary>
	void Finish()
	{
		_throw = ThrowStage.None;
		if ( Streak is not null )
		{
			// the next smoke comes out as the first did
			ViewModel?.GetComponent<IWWeaponView>()?.Play( "raise" );
			_handsFree = MathF.Max( DeployTime, 0.1f );
			return;
		}
		if ( !IsGrenade ) return;
		if ( OffhandThrow ) { BackToWeapon(); return; }
		_raised = 0;
		ViewModel?.GetComponent<IWWeaponView>()?.Idle();
		if ( _throwLast && Inventory is { } inventory && inventory.GetBestItem() is { ShouldAvoid: false } best && best != this ) inventory.Switch( best );
	}

	void StopThrow()
	{
		_throw = ThrowStage.None;
		_throwAsked = _detonateAsked = false;
	}

	/// <summary>Runs down the fuse of one that burns in the hand. Kept too long, it goes off there.</summary>
	bool Cook( PlayerController player, ThrowData thrown )
	{
		if ( !thrown.CooksOff ) return false;
		_fuseLeft -= Time.Delta;
		if ( _fuseLeft > 0 ) return false;
		_throwLast = Ammo1 <= 1;
		HostThrow( player.EyeTransform.Position, Vector3.Zero, 0 );
		Finish();
		return true;
	}

	/// <summary>
	/// The game's Weapon_Throw_Grenade: the way the thrower looks, some of it up and some of it level whatever way that is,
	/// with as much of the thrower's own movement as goes the same way.
	/// </summary>
	static Vector3 ThrowVelocity( PlayerController player, ThrowData thrown )
	{
		var forward = player.EyeTransform.Rotation.Forward;
		var velocity = forward * thrown.Speed + Vector3.Up * thrown.SpeedUp + forward.WithZ( 0 ).Normal * thrown.SpeedForward;
		var way = velocity.Normal;
		return velocity + way * player.Velocity.Dot( way );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void HostThrow( Vector3 position, Vector3 velocity, float fuse )
	{
		if ( IsInsertion || Info is not { Data.Thrown: { } thrown } info || Holder is not { } holder || !TakePrimaryAmmo() ) return;
		// no further from the thrower than lag can account for, and no harder or longer than it is ever thrown
		var body = holder.GameObject;
		if ( position.Distance( body.WorldPosition ) > 256 ) position = AimRay.Position;
		velocity = velocity.ClampLength( MathF.Abs( thrown.Speed ) + MathF.Abs( thrown.SpeedUp ) + MathF.Abs( thrown.SpeedForward ) + 2000 );
		if ( Streak is not null && Refused( body ) ) return;
		IWGrenade.Throw( Scene, GameIdent, info, body, position, velocity, Math.Clamp( fuse, 0, thrown.Fuse ) );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void HostDetonate()
	{
		if ( Holder is not { } holder ) return;
		foreach ( var charge in IWGrenade.Charges( Scene, holder.GameObject, WeaponName ).ToList() ) charge.Detonate();
	}

	/// <summary>Some things are set standing still.</summary>
	void StandStill()
	{
		if ( !AtTablet && (IsProxy || _throw is not (ThrowStage.Hold or ThrowStage.Throw) || Info?.Data.Thrown is not { HoldsStill: true }) ) return;
		if ( Holder is not PlayerController player || !player.Body.IsValid() || !player.IsOnGround ) return;
		player.WishVelocity = Vector3.Zero;
		player.Body.Velocity = player.GroundVelocity.WithZ( player.Body.Velocity.z );
	}

	/// <summary>With none left there is nothing in the hand for others to see.</summary>
	void ShowThrown()
	{
		if ( Info?.Data.Thrown is null || !WorldModel.IsValid() ) return;
		if ( WorldModel.GetComponent<ModelRenderer>( true ) is { } shown ) shown.Enabled = !Spent;
	}

	/// <summary>The game marks the middle of the view for grenades, and shows nothing for what is set down.</summary>
	void DrawThrowMark( WeaponData data )
	{
		if ( !Spent ) DrawMiddleMark( data );
	}

	void DrawMiddleMark( WeaponData data )
	{
		if ( !Scene.Camera.IsValid() || data.ReticleCenterSize <= 0 || ContentMount?.MaterialImage( data.ReticleCenter ) is not { } mark ) return;
		var screen = Scene.Camera.ScreenRect.Size;
		float size = data.ReticleCenterSize * screen.y / 480f;
		Scene.Camera.Hud.DrawTexture( mark, new Rect( (screen - size) / 2, size ) );
	}
}
