using IWEngine.Formats;

namespace IWEngine;

/// <summary>What the hands do besides firing: a swing of the knife, and putting on and taking off night vision goggles.</summary>
public sealed partial class IWWeapon : IScenePhysicsEvents
{
	[ConVar( "cod4.key_melee", ConVarFlags.Saved, Help = "Key that swings the knife with a Call of Duty weapon out" )]
	public static string MeleeKey { get; set; } = "H";

	[ConVar( "cod4.key_nightvision", ConVarFlags.Saved, Help = "Key that puts on and takes off Call of Duty's night vision goggles with one of its weapons out" )]
	public static string NightVisionKey { get; set; } = "N";

	/// <summary>The game's player_meleeRange, player_meleeWidth and player_meleeHeight.</summary>
	const float MeleeRange = 64, MeleeWidth = 10, MeleeHeight = 10;

	// the hands are taken up until this is over: no firing, aiming, reloading or sprinting
	TimeUntil _handsFree;
	// when the knife reaches what it is swung at
	TimeUntil? _knifeLands;
	// whether it is the knife that has them
	bool _knifing;

	internal bool Busy => _handsFree > 0 || _throw != ThrowStage.None;

	internal static bool KeyPressed( string key ) => !string.IsNullOrWhiteSpace( key ) && Input.Keyboard.Pressed( key.Trim() );

	public override bool CanReload() => !Busy && base.CanReload();

	protected override void Think()
	{
		base.Think();
		if ( Holder is not PlayerController player || Info is not { } info ) return;
		IWNightVision.Local?.WeaponOut();

		if ( _knifeLands is { } lands && lands <= 0 )
		{
			_knifeLands = null;
			Stab( player, info.Data );
		}
		if ( _knifeLands is not null ) TurnToTarget( player );
		if ( Streak is not null )
		{
			WorkStreak( player, info );
			if ( AtTablet ) return;
		}
		else if ( info.Data.Thrown is { } thrown ) WorkThrow( player, info, thrown );
		if ( WorkOffhand( info ) ) return;
		WorkLauncher();
		if ( KeyPressed( MeleeKey ) ) Melee( player, Info );
		else if ( KeyPressed( NightVisionKey ) ) ToggleGoggles( player, Info );
	}

	protected override void OnHolstered()
	{
		_knifeLands = null;
		_lungeSpeed = 0;
		_handsFree = 0;
		StopThrow();
		StopStreak();
		StopOffhand();
		base.OnHolstered();
		LeaveLauncher();
	}

	void TakeHands( string role, float time, string next = null, string sound = null )
	{
		// as with firing, a sprint under way does not carry on afterwards until run is pressed afresh
		_sprintBroken = true;
		_handsFree = time;
		_knifing = role is "melee" or "melee_charge";
		SetNextFire( time );
		ViewModel?.GetComponent<IWWeaponView>()?.Play( role, next );
		HandSound( sound ?? role );
	}

	/// <summary>
	/// The game's knife: it can be swung whenever a shot could be fired, and during a reload, which it gives up, but not
	/// while looking through a scope. At someone just out of reach it lunges, with a swing of its own. Either way the gun
	/// is then pulled out again, quicker than when it is first drawn.
	/// </summary>
	void Melee( PlayerController player, WeaponInfo info )
	{
		var data = info.Data;
		if ( Busy || NextPrimaryFire > 0 || _burstLeft > 0 || data.MeleeDamage <= 0 || data.MeleeTime <= 0 ) return;
		if ( Aim > 0 && data.AimOverlayed ) return;
		if ( !info.Durations.ContainsKey( "melee" ) ) return;
		if ( IsReloading ) CancelReload();

		bool charge = Lunge( player ) && data.MeleeChargeTime > 0 && info.Durations.ContainsKey( "melee_charge" );
		_knifeLands = charge ? data.MeleeChargeDelay : data.MeleeDelay;
		bool raise = data.KnifeModel is not null && data.QuickRaiseTime > 0;
		TakeHands( charge ? "melee_charge" : "melee", (charge ? data.MeleeChargeTime : data.MeleeTime) + (raise ? data.QuickRaiseTime : 0),
			raise ? "quick_raise" : null, "melee" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	void Stab( PlayerController player, WeaponData data )
	{
		var tr = KnifeTrace( player.EyeTransform );
		if ( !tr.Hit ) return;
		// looked at first: whoever the knife kills is gone once it has
		bool flesh = IsFlesh( tr );
		// the game adds up to four at random
		ShootBullet( tr, (T4.WawPerks.Has( player, T4.WawPerk.Bowie ) ? T4.WawPerks.BowieDamage : data.MeleeDamage) + Game.Random.Int( 0, 4 ), Ballistics.Force, ["melee"], hitboxTags: false );

		KnifeHitSound( tr.EndPosition, flesh );
		if ( flesh && ViewModel?.GetComponent<SkinnedModelRenderer>()?.GetBoneObject( "tag_knife_fx" ) is { } blade )
			IWFx.Play( Scene, ContentMount, "impacts/flesh_hit_knife", blade.WorldTransform, blade );
	}

	/// <summary>Whether a hit is on someone, or on a body left behind.</summary>
	internal static bool IsFlesh( in SceneTraceResult tr ) => IsFlesh( tr.GameObject, tr.Surface );

	internal static bool IsFlesh( GameObject hit, Surface surface )
	{
		if ( hit.IsValid()
			&& (hit.GetComponentInParent<PlayerController>().IsValid() || hit.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid()) ) return true;
		for ( int i = 0; i < 4 && surface.IsValid(); i++, surface = surface.GetBaseSurface() )
			if ( surface.ResourceName?.Contains( "flesh", StringComparison.OrdinalIgnoreCase ) == true ) return true;
		return false;
	}

	/// <summary>
	/// The game's Melee_Trace: a line ahead and four more to the corners about its end, and if none meets anything, two
	/// across between the corners. The first to hit counts.
	/// </summary>
	SceneTraceResult KnifeTrace( Transform eye )
	{
		Vector3 Reach( float across, float up ) =>
			eye.Position + eye.Rotation.Forward * MeleeRange + eye.Rotation.Right * across * MeleeWidth + eye.Rotation.Up * up * MeleeHeight;
		SceneTraceResult Line( Vector3 from, Vector3 to ) => BulletTrace( new Ray( from, (to - from).Normal ), from.Distance( to ), 0 ).Run();

		Vector3[] ends = [Reach( 0, 0 ), Reach( 1, 1 ), Reach( -1, 1 ), Reach( 1, -1 ), Reach( -1, -1 )];
		SceneTraceResult tr = default;
		foreach ( var end in ends )
			if ( (tr = Line( eye.Position, end )).Hit ) return tr;
		for ( int i = 1; i < ends.Length; i += 2 )
			if ( (tr = Line( ends[i], ends[i + 1] )) is { Hit: true, StartedSolid: false } ) return tr;
		tr.Hit = false;
		return tr;
	}

	/// <summary>A gun with no animation for the goggles stays ready in the hands, and only the view changes.</summary>
	void ToggleGoggles( PlayerController player, WeaponInfo info )
	{
		if ( Busy || IsReloading || NextPrimaryFire > 0 || _burstLeft > 0 ) return;
		bool on = !IWNightVision.Worn;
		var role = on ? "nvg_on" : "nvg_off";
		var animated = info.Durations.ContainsKey( role ) ? info.Data : null;
		if ( on ) IWNightVision.PutOn( player, ContentMount, animated );
		else IWNightVision.Local.TakeOff( animated );

		if ( animated is not null )
		{
			TakeHands( role, on ? animated.GogglesOnTime : animated.GogglesOffTime );
			return;
		}
		// the game has a sound of their own for this, which only the wearer hears
		PlayAlias( on ? "item_nightvision_on" : "item_nightvision_off" );
		HandSound( role );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void HandSound( string role ) => PlayRole( IsProxy ? role + "_world" : role );

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void KnifeHitSound( Vector3 position, bool flesh )
	{
		var alias = flesh ? "melee_knife_hit_body" : "melee_knife_hit_other";
		if ( Application.IsDedicatedServer || ContentMount?.PickSound( alias ) is not { } file ) return;
		if ( Sound.PlayFile( file, ContentMount.Level( alias ) ) is { } handle ) handle.Position = position;
	}
}
