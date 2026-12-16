using IWEngine.Formats;
using IWEngine.IW4;

namespace IWEngine;

/// <summary>
/// Calling in a killstreak: pressing the button, picking a place on the tablet's map, looking through the tablet at what
/// has been sent, throwing the smoke, or standing the sentry gun up.
/// </summary>
public sealed partial class IWWeapon
{
	/// <summary>The button's signal goes a moment after the press, and the tablet goes black before it shows anything.</summary>
	const float SignalTime = 0.2f, TabletFade = 0.75f;
	/// <summary>How far ahead a sentry gun is stood, and how level the ground has to be under it.</summary>
	const float PlaceReach = 70, PlaceLevel = 0.7f;

	StreakInfo _streak;
	internal StreakInfo Streak => _streak ??= ContentMount?.StreakOf( WeaponName );

	TimeUntil? _signal, _rideAt, _detonatorAway;
	TimeSince? _tabletDark;
	GameObject _outline;
	string _told;
	TimeSince _toldAt = 100;

	/// <summary>Whether the tablet has been looked at since it was taken out, and whether it is being looked at now.</summary>
	bool _opened, _looking;
	/// <summary>What was in the hands before, which comes back once this is done with.</summary>
	BaseInventoryItem _before;

	/// <summary>Whether it is called in on the tablet, which is looked at as soon as it is out.</summary>
	bool HasTablet => Streak.Use is StreakUse.Map or StreakUse.Ride;

	/// <summary>Whether the player's attention is on the tablet, which they stand still for.</summary>
	bool AtTablet => Streak is not null && !IsProxy && IsActive && (_tabletDark is not null || Mw2TargetMap.Local is not null || Mw2RideView.Local is not null);

	/// <summary>It is called in as often as wanted: there is nothing to run out of.</summary>
	void SetupStreak( WeaponData data )
	{
		UsesAmmo = UsesClips = false;
		StartingAmmo = 0;
		PrimaryAmmoType = null;
		PrimaryAutomatic = false;
		PrimaryDelay = 0.2f;
		DeployTime = data.RaiseTime > 0 ? data.RaiseTime : data.QuickRaiseTime;
		(PreferredSlot, HoldType) = (5, Streak.Use == StreakUse.Marker ? WeaponHolds.Throwable : WeaponHolds.Item);
	}

	/// <summary>Finds out what this has taken the place of, which the inventory says right after it has been taken out.</summary>
	void WatchHands()
	{
		if ( Streak is null || IsProxy || Inventory is not { } inventory ) return;
		inventory.ActiveItemChanged += Changed;

		void Changed( BaseInventoryItem from, BaseInventoryItem to )
		{
			inventory.ActiveItemChanged -= Changed;
			if ( to == this && from.IsValid() && from is not IWWeapon { Streak: not null } ) _before = from;
		}
	}

	/// <summary>The weapon there was before comes back, as it does in the game. Alone in the hands, this stays out.</summary>
	void GoBack()
	{
		if ( Inventory is not { } inventory || !IsActive ) return;
		var back = _before.IsValid() && _before.Inventory == inventory ? _before
			: inventory.Items.Where( i => i is not IWWeapon { Streak: not null } && !i.ShouldAvoid && i.CanSwitchTo() ).MaxBy( i => i.Value );
		if ( back.IsValid() ) inventory.Switch( back );
	}

	void WorkStreak( PlayerController player, WeaponInfo info )
	{
		DrawTold();
		if ( Streak.Use == StreakUse.Marker )
		{
			if ( _throw == ThrowStage.None && Input.Pressed( "attack1" ) && !MayCall( player ) ) return;
			WorkThrow( player, info, info.Data.Thrown );
			return;
		}

		if ( _signal is { } signal && signal <= 0 )
		{
			_signal = null;
			HostCall( player.WorldPosition, player.EyeAngles.yaw );
		}
		// once it has been called in, the detonator is put away
		if ( _detonatorAway is { } away )
		{
			if ( away > 0 ) return;
			_detonatorAway = null;
			GoBack();
			return;
		}
		if ( Streak.Use == StreakUse.Place ) ShowOutline( player );
		if ( _tabletDark is { } dark )
		{
			DrawDark( Math.Clamp( dark / TabletFade, 0, 1 ) );
			// the host may not have sent it after all
			if ( Mw2RideView.Local is not null || dark > 3 ) _tabletDark = null;
			return;
		}
		if ( Mw2RideView.Local is not null || Mw2TargetMap.Local is not null ) { _looking = true; return; }
		if ( _looking )
		{
			_looking = false;
			GoBack();
			return;
		}
		// the tablet is looked at as soon as it is out, whatever the player is doing
		bool itself = HasTablet && !_opened;
		if ( !itself && (!Input.Pressed( "attack1" ) || Sprinting) || Busy || NextPrimaryFire > 0 || _drawn > 0 ) return;
		_opened = true;
		if ( !MayCall( player ) ) return;

		switch ( Streak.Use )
		{
			case StreakUse.Map:
				Mw2TargetMap.Open( player, Streak, ( place, yaw ) =>
				{
					if ( !IsValid || !IsActive ) return;
					SetNextFire( 1 );
					HandSound( "detonate" );
					HostCall( place, yaw );
				} );
				return;

			case StreakUse.Ride:
				_tabletDark = 0;
				SetNextFire( 1 );
				HandSound( "detonate" );
				HostRide();
				return;

			case StreakUse.Place:
				if ( !FindStand( player, out var stand, out float yaw ) ) return;
				SetNextFire( 1 );
				HostCall( stand, yaw );
				GoBack();
				return;

			default:
				_signal = SignalTime;
				float press = info.Durations.GetValueOrDefault( "detonate", 0.5f );
				_detonatorAway = MathF.Max( press, SignalTime + 0.1f );
				TakeHands( "detonate", press );
				return;
		}
	}

	/// <summary>Whether it can be called in now, saying why not.</summary>
	bool MayCall( PlayerController player )
	{
		if ( Mw2Emp.Jams( Scene, player.GameObject ) ) Tell( Mw2Text.Say( "MP_UNAVAILABLE_WHEN_EMP", "Killstreak unavailable during EMP." ) );
		else if ( Scene.GetAllComponents<Mw2Nuke>().Any() ) Tell( Mw2Text.Say( "MP_NUKE_ALREADY_INBOUND", "Tactical Nuke already inbound!" ) );
		else if ( IsOut( player.GameObject ) )
			Tell( Streak.Kind is StreakKind.Airstrike or StreakKind.Support ? $"{Streak.Title} not available" : Mw2Text.Say( "MP_AIR_SPACE_TOO_CROWDED", "Air space too crowded." ) );
		else return true;
		return false;
	}

	/// <summary>Whether one is out already of what there can only be one of.</summary>
	bool IsOut( GameObject caller ) => Streak.Kind switch
	{
		StreakKind.Helicopter or StreakKind.PaveLow or StreakKind.Gunner => Scene.GetAllComponents<Mw2Helicopter>().Any( h => h.Caller == caller && h.Kind == Streak.Kind ),
		StreakKind.Ac130 => Scene.GetAllComponents<Mw2Gunship>().Any(),
		// the first game has one of each at a time in the whole level
		StreakKind.Airstrike => Scene.GetAllComponents<IW3.Cod4Airstrike>().Any(),
		StreakKind.Support => Scene.GetAllComponents<IW3.Cod4Helicopter>().Any(),
		StreakKind.Predator => Scene.GetAllComponents<Mw2Predator>().Any( p => p.Caller == caller ),
		_ => false,
	};

	void Tell( string what ) => (_told, _toldAt) = (what, 0);

	void DrawTold()
	{
		if ( _told is null || _toldAt > 2.5f || !Scene.Camera.IsValid() ) return;
		var screen = Scene.Camera.ScreenRect.Size;
		float unit = screen.y / 480f;
		Mw2Text.Draw( Scene.Camera.Hud, _told, new Vector2( screen.x / 2, 115 * unit ), 0.375f * Mw2Text.MenuScale * unit, Color.White.WithAlpha( Math.Clamp( (2.5f - _toldAt) * 2, 0, 1 ) ), 0.5f, mount: IWGameMount.Of( Streak.Game ) );
	}

	void DrawDark( float share )
	{
		if ( !Scene.Camera.IsValid() ) return;
		var screen = Scene.Camera.ScreenRect.Size;
		Scene.Camera.Hud.DrawRect( new Rect( 0, 0, screen.x, screen.y ), Color.Black.WithAlpha( share ) );
	}

	// ---- on the host -------------------------------------------------------------------------

	[Rpc.Host( NetFlags.OwnerOnly )]
	void HostCall( Vector3 place, float yaw )
	{
		if ( Streak is null || Streak.Use is StreakUse.Ride or StreakUse.Marker || Holder is not PlayerController player || Refused( player.GameObject ) ) return;
		if ( Streak.Use == StreakUse.Place && place.Distance( player.WorldPosition ) > PlaceReach * 3 ) return;
		StreakCalls.Call( Scene, Streak.Kind, player.GameObject, place, yaw );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void HostRide()
	{
		if ( Streak?.Use == StreakUse.Ride ) _rideAt = TabletFade;
	}

	/// <summary>Sends what the tablet looks through, once it has gone black.</summary>
	void SendRide()
	{
		if ( !Networking.IsHost || _rideAt is not { } ready || ready > 0 ) return;
		_rideAt = null;
		if ( !IsActive || Holder is not PlayerController player || Refused( player.GameObject ) ) return;
		StreakCalls.Call( Scene, Streak.Kind, player.GameObject, player.WorldPosition, player.EyeAngles.yaw );
	}

	bool Refused( GameObject caller ) => Mw2Emp.Jams( Scene, caller ) || Scene.GetAllComponents<Mw2Nuke>().Any() || IsOut( caller );

	// ---- standing up a sentry gun --------------------------------------------------------------

	bool FindStand( PlayerController player, out Vector3 stand, out float yaw )
	{
		yaw = player.EyeAngles.yaw;
		var ahead = Rotation.FromYaw( yaw ).Forward;
		stand = player.WorldPosition + ahead * PlaceReach;
		if ( !player.IsOnGround ) return false;
		var chest = player.WorldPosition + Vector3.Up * 40;
		var down = Scene.Trace.Ray( chest + ahead * PlaceReach, chest + ahead * PlaceReach + Vector3.Down * 80 )
			.WithoutTags( "trigger", "player", "playercontroller", "debris" ).IgnoreGameObjectHierarchy( player.GameObject ).Run();
		if ( !down.Hit || down.StartedSolid || down.Normal.z < PlaceLevel ) return false;
		stand = down.EndPosition;
		// room for it, and nothing between it and the player
		return !Scene.Trace.Box( new Vector3( 28, 28, 36 ), chest, stand + Vector3.Up * 30 )
			.WithoutTags( "trigger", "player", "playercontroller", "debris" ).IgnoreGameObjectHierarchy( player.GameObject ).Run().Hit;
	}

	/// <summary>The sentry gun carried ahead of the player, glowing yellow where it can be stood and red where it cannot.</summary>
	void ShowOutline( PlayerController player )
	{
		bool fits = FindStand( player, out var stand, out float yaw );
		Mw2Text.Hint( Scene, fits ? Mw2Text.Say( "SENTRY_PLACE", "Press ^3[{+attack}]^7 to place the turret." ) : Mw2Text.Say( "SENTRY_CANNOT_PLACE", "Move the turret to a valid location." ) );
		if ( ContentMount?.LoadModel( fits ? "sentry_minigun_obj" : "sentry_minigun_obj_red" ) is not { } model ) return;
		if ( !_outline.IsValid() )
		{
			_outline = Scene.CreateObject( true );
			_outline.Name = "sentry gun outline";
			_outline.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			var renderer = _outline.AddComponent<ModelRenderer>();
			renderer.LodOverride = 0;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
		_outline.GetComponent<ModelRenderer>().Model = model;
		_outline.WorldPosition = stand;
		_outline.WorldRotation = Rotation.FromYaw( yaw );
	}

	void StopStreak()
	{
		_signal = _rideAt = _detonatorAway = null;
		_opened = _looking = false;
		_tabletDark = null;
		_outline?.Destroy();
		_outline = null;
		if ( Streak is null || IsProxy ) return;
		Mw2TargetMap.Close();
		Mw2RideView.Local?.GameObject.Destroy();
	}
}

/// <summary>Sends what has been called in. On the host.</summary>
static class StreakCalls
{
	internal static void Call( Scene scene, StreakKind kind, GameObject caller, Vector3 at, float yaw )
	{
		switch ( kind )
		{
			case StreakKind.Uav or StreakKind.CounterUav: Mw2Uav.Call( scene, caller, at, kind == StreakKind.CounterUav ); break;
			case StreakKind.CarePackage: Mw2Delivery.Call( scene, caller, at, CrateKind.Package ); break;
			case StreakKind.SentryDrop: Mw2Delivery.Call( scene, caller, at, CrateKind.Sentry ); break;
			case StreakKind.Emergency: Mw2Delivery.Call( scene, caller, at, CrateKind.Emergency ); break;
			case StreakKind.Sentry: Mw2Sentry.Stand( scene, caller, at, yaw ); break;
			case StreakKind.Precision or StreakKind.Stealth or StreakKind.Harrier: Mw2Airstrike.Call( scene, caller, kind, at, yaw ); break;
			case StreakKind.Helicopter or StreakKind.PaveLow or StreakKind.Gunner: Mw2Helicopter.Call( scene, caller, kind, at ); break;
			case StreakKind.Predator: Mw2Predator.Call( scene, caller, at, yaw ); break;
			case StreakKind.Ac130: Mw2Gunship.Call( scene, caller, at ); break;
			case StreakKind.Emp: Mw2Emp.Call( scene, caller ); break;
			case StreakKind.Radar: IW3.Cod4Uav.Call( scene, caller, at ); break;
			case StreakKind.Airstrike: IW3.Cod4Airstrike.Call( scene, caller, at ); break;
			case StreakKind.Support: IW3.Cod4Helicopter.Call( scene, caller, at ); break;
			case StreakKind.Nuke: Mw2Nuke.Call( scene, caller ); break;
		}
	}
}
