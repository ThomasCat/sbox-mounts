using System.Collections;

namespace IWEngine;

public sealed partial class IWNpc
{
	/// <summary>The cover he is in or on his way to, which nobody else may have.</summary>
	internal CoverSpot Spot { get; private set; }

	void TakeCover( CoverSpot spot )
	{
		LeaveCover();
		Spot = spot;
		spot.Owner = this;
	}

	void LeaveCover()
	{
		if ( Spot is null ) return;
		if ( Spot.Owner == this ) Spot.Owner = null;
		Spot = null;
	}

	float _nextBlind, _nextSuppress, _nextPeek;

	// of the animations named, which are all that either game has, one of those his own has
	string Any( params string[] names ) => ContentMount?.AnyAnim( names );
	string First( params string[] names ) => ContentMount?.FirstAnim( names );
	string Nth( string stem, int count ) => Any( [.. Enumerable.Range( 1, count ).Select( i => stem + i )] );

	/// <summary>The game's name for an animation in the kind of cover he is in, or null if it has none for that.</summary>
	string HideAnim( string what ) => (Spot?.Kind, _crouched, what) switch
	{
		(CoverKind.Left, false, "idle") => "corner_standL_alert_idle",
		(CoverKind.Left, false, "twitch") => Nth( "corner_standL_alert_twitch0", 7 ),
		(CoverKind.Left, false, "flinch") => "corner_standL_flinch",
		(CoverKind.Left, false, "reload") => "corner_standL_reload_v1",
		(CoverKind.Left, false, "look") => "corner_standL_look",
		(CoverKind.Left, false, "grenade") => Any( "corner_standL_grenade_A", "corner_standL_grenade_B" ),
		(CoverKind.Left, false, "blind") => Any( "corner_standL_blindfire_v1", "corner_standL_blindfire_v2", "corner_standL_rambo_set" ),
		(CoverKind.Left, false, "pain") => Any( "corner_standL_pain", "corner_standL_painB", "corner_standL_painC", "corner_standL_painD", "corner_standL_painE" ),
		(CoverKind.Left, false, "death") => Any( "corner_standL_deathA", "corner_standL_deathB" ),
		(CoverKind.Left, true, "idle") => "CornerCrL_alert_idle",
		(CoverKind.Left, true, "reload") => Any( "CornerCrL_reloadA", "CornerCrL_reloadB" ),
		(CoverKind.Left, true, "look") => "CornerCrL_look_fast",
		(CoverKind.Left, true, "grenade") => Any( "CornerCrL_grenadeA", "CornerCrL_grenadeB" ),
		(CoverKind.Left, true, "pain") => Any( "CornerCrL_painB" ),
		(CoverKind.Left, true, "death") => Any( "CornerCrL_death_side", "CornerCrL_death_back" ),

		(CoverKind.Right, false, "idle") => "corner_standR_alert_idle",
		(CoverKind.Right, false, "twitch") => Nth( "corner_standR_alert_twitch0", 7 ),
		(CoverKind.Right, false, "flinch") => Any( "corner_standR_flinch", "corner_standR_flinchB" ),
		(CoverKind.Right, false, "reload") => "corner_standR_reload_v1",
		(CoverKind.Right, false, "look") => "corner_standR_look",
		(CoverKind.Right, false, "grenade") => Any( "corner_standR_grenade_A", "corner_standR_grenade_B" ),
		(CoverKind.Right, false, "blind") => Any( "corner_standR_blindfire_v1", "corner_standR_blindfire_v2", "corner_standR_rambo_short", "corner_standR_rambo_med" ),
		(CoverKind.Right, false, "pain") => Any( "corner_standR_pain", "corner_standR_painB", "corner_standR_painC" ),
		(CoverKind.Right, false, "death") => Any( "corner_standR_deathA", "corner_standR_deathB" ),
		(CoverKind.Right, true, "idle") => "CornerCrR_alert_idle",
		(CoverKind.Right, true, "twitch") => Nth( "CornerCrR_alert_twitch_v", 3 ),
		(CoverKind.Right, true, "reload") => Any( "CornerCrR_reloadA", "CornerCrR_reloadB" ),
		(CoverKind.Right, true, "grenade") => "CornerCrR_grenadeA",
		(CoverKind.Right, true, "pain") => Any( "CornerCrR_alert_painA", "CornerCrR_alert_painC" ),
		(CoverKind.Right, true, "death") => Any( "CornerCrR_alert_death_slideout", "CornerCrR_alert_death_back" ),

		(CoverKind.Stand, _, "idle") => "coverstand_hide_idle",
		(CoverKind.Stand, _, "twitch") => Nth( "coverstand_hide_idle_twitch0", 5 ),
		(CoverKind.Stand, _, "flinch") => Nth( "coverstand_react0", 4 ),
		(CoverKind.Stand, _, "reload") => "coverstand_reloadA",
		(CoverKind.Stand, _, "look") => Any( "coverstand_look_quick", "coverstand_look_quick_v2" ),
		(CoverKind.Stand, _, "grenade") => Any( "coverstand_grenadeA", "coverstand_grenadeB" ),
		(CoverKind.Stand, _, "blind") => Any( "coverstand_blindfire_1", "coverstand_blindfire_2" ),
		(CoverKind.Stand, _, "pain") => Any( "coverstand_pain_groin", "coverstand_pain_leg" ),
		(CoverKind.Stand, _, "death") => Any( "coverstand_death_left", "coverstand_death_right" ),

		(CoverKind.Crouch, _, "idle") => "covercrouch_hide_idle",
		(CoverKind.Crouch, _, "twitch" or "flinch") => Nth( "covercrouch_twitch_", 4 ),
		(CoverKind.Crouch, _, "reload") => "covercrouch_reload_hide",
		(CoverKind.Crouch, _, "look") => "covercrouch_hide_look",
		(CoverKind.Crouch, _, "grenade") => Any( "covercrouch_grenadeA", "covercrouch_grenadeB" ),
		(CoverKind.Crouch, _, "blind") => Nth( "covercrouch_blindfire_", 4 ),
		(CoverKind.Crouch, _, "pain") => Any( "covercrouch_pain_right", "covercrouch_pain_front", "covercrouch_pain_left_3" ),
		(CoverKind.Crouch, _, "death") => Nth( "covercrouch_death_", 3 ),
		_ => null,
	};

	void HideIdle()
	{
		if ( Spot is not { } spot || HideAnim( "idle" ) is not { } idle ) return;
		_yaw = spot.HideYaw;
		Pose( idle );
	}

	/// <summary>Plays one of his cover's animations, if it has one for that.</summary>
	IEnumerator Hidden( string what )
	{
		if ( Spot is not { } spot || HideAnim( what ) is not { } name || Body.Clip( name ) is null ) { yield return HideFor( 0.2f ); yield break; }
		_yaw = spot.HideYaw;
		if ( what == "reload" ) yield return Reload( name );
		else yield return Do( name, turns: false );
		HideIdle();
	}

	IEnumerator HideFor( float time )
	{
		HideIdle();
		float until = Time.Now + time;
		while ( Time.Now < until ) yield return null;
	}

	/// <summary>
	/// The game's way of fighting from cover. Under fire he keeps down, firing blind or throwing something now and then; when
	/// his enemy can be seen he steps out and shoots; when he only knows where he is he keeps him down or lies in wait; and
	/// after some seconds with nothing to shoot at he goes looking for him.
	/// </summary>
	IEnumerator HoldCover( CoverSpot spot )
	{
		StopShooting();
		yield return HideFor( Game.Random.Float( 0.05f, 0.5f ) );
		float bored = Time.Now + Game.Random.Float( 4, 9 ), twitch = Time.Now + Game.Random.Float( 3, 8 );
		_nextPeek = Time.Now + Game.Random.Float( 2, 5 );

		while ( _foe is { } foe && Spot == spot )
		{
			if ( !Serves( spot ) ) break;
			if ( EnemyVisible && EnemyDistance < 160 ) break;

			if ( Empty ) { yield return Hidden( "reload" ); Gun?.Refill(); continue; }

			if ( Suppressed )
			{
				if ( !Ally && Automatic && Time.Now > _nextBlind && HideAnim( "blind" ) is not null )
				{
					_nextBlind = Time.Now + Game.Random.Float( 3, 12 );
					_sprays = true;
					yield return Hidden( "blind" );
					_sprays = false;
					continue;
				}
				if ( EnemyDistance > 350 && MayThrow() ) { yield return ThrowFromCover(); continue; }
				if ( Time.Now - _whizzed < 0.6f && Game.Random.Float() < 0.5f ) { yield return Hidden( "flinch" ); continue; }
				if ( Loaded < 0.4f ) { yield return Hidden( "reload" ); continue; }
				if ( Game.Random.Float() < 0.1f ) Call( "inform_suppressed_generic", 8 );
				yield return HideFor( Game.Random.Float( 0.3f, 0.8f ) );
				continue;
			}

			bool could = Battle.Cover.Sees( spot, foe.Visible ? EyeOf( foe.Who ) : foe.At + Vector3.Up * 55 );
			if ( could && UnseenFor < 4 )
			{
				if ( EnemyDistance > 750 && MayThrow() ) { yield return ThrowFromCover(); continue; }
				yield return StepOut( spot, false );
				bored = Time.Now + Game.Random.Float( 2, 6 );
				yield return HideFor( Game.Random.Float( 0.4f, 1.4f ) );
				continue;
			}
			if ( CanSuppress && could && Time.Now > _nextSuppress )
			{
				_nextSuppress = Time.Now + Game.Random.Float( 3, 20 );
				// either keeps him down, or waits with his gun on where he will show himself
				bool wait = Time.Now - _whizzed > 5 && Game.Random.Float() < 0.66f;
				yield return StepOut( spot, !wait, wait ? Game.Random.Float( 6, 20 ) : Game.Random.Float( 2, 5 ) );
				continue;
			}
			if ( EnemyDistance > 350 && UnseenFor > 2 && MayThrow() ) { yield return ThrowFromCover(); continue; }
			if ( Loaded < 0.4f ) { yield return Hidden( "reload" ); continue; }

			if ( UnseenFor > 3 && Time.Now > bored )
			{
				// enough of this: to cover nearer him, or straight to where he was
				_charging = Time.Now + 12;
				if ( FindCover() is { } nearer && nearer != spot && nearer.Position.Distance( foe.At ) < spot.Position.Distance( foe.At ) - 64 ) { _moveUp = true; yield break; }
				if ( Lead is null ) { yield return Seek(); yield break; }
				_charging = 0;
				bored = Time.Now + Game.Random.Float( 4, 8 );
			}
			if ( Time.Now > _nextPeek )
			{
				_nextPeek = Time.Now + Game.Random.Float( 4, 15 );
				yield return Hidden( "look" );
				// having looked, he knows if there was anyone there
				if ( foe.Who.IsValid() && Clear( spot.ShootFrom, EyeOf( foe.Who ), foe.Who ) ) (foe.Seen, foe.Known, foe.At) = (Time.Now, Time.Now, foe.Who.WorldPosition);
				continue;
			}
			if ( Time.Now > twitch )
			{
				twitch = Time.Now + Game.Random.Float( 5, 12 );
				yield return Hidden( "twitch" );
				continue;
			}
			yield return HideFor( Game.Random.Float( 0.3f, 0.4f ) );
		}
		if ( _foe is not null && Spot == spot ) LeaveCover();
	}

	/// <summary>He is to leave the cover he is in for other cover, good as it is.</summary>
	bool _moveUp;

	IEnumerator ThrowFromCover()
	{
		if ( HideAnim( "grenade" ) is not { } anim ) yield break;
		_yaw = Spot.HideYaw;
		yield return Throw( anim );
		HideIdle();
	}

	/// <summary>How he stands to shoot out of cover: the animations out to it and back, the pose, and the way he faces in it.</summary>
	readonly record struct Stand( string Out, string Pose, AimSet Aim, string Back, float Yaw );

	string Version( string stem, int count ) => Any( [.. Enumerable.Range( 1, count ).Select( i => i > 1 ? $"{stem}_v{i}" : stem )] );

	Stand ChooseStand( CoverSpot spot, Vector3 at )
	{
		float off = MathX.DeltaDegrees( spot.Yaw, YawTo( at ) );
		switch ( spot.Kind )
		{
			case CoverKind.Left when !_crouched:
				if ( off > 38 ) return new( Version( "corner_standL_trans_alert_2_A", 3 ), "exposed_aim_5", AimSet.Stand, Version( "corner_standL_trans_A_2_alert", 2 ), spot.Yaw + 49 );
				if ( !Shotgun && off > -20 && Game.Random.Float() < 0.5f ) return new( "CornerStndL_alert_2_lean", "CornerStndL_lean_aim_5", AimSet.LeanLeft, "CornerStndL_lean_2_alert", spot.Yaw );
				return new( Version( "corner_standL_trans_alert_2_B", 2 ), "exposed_aim_5", AimSet.Stand, Version( "corner_standL_trans_B_2_alert", 2 ), spot.Yaw );
			case CoverKind.Left:
				return off > 31 ? new( "CornerCrL_trans_alert_2_A", "exposed_crouch_aim_5", AimSet.Crouch, "CornerCrL_trans_A_2_alert", spot.Yaw + 45 )
					: new( "CornerCrL_trans_alert_2_B", "exposed_crouch_aim_5", AimSet.Crouch, "CornerCrL_trans_B_2_alert", spot.Yaw );
			case CoverKind.Right when !_crouched:
				if ( off < -38 ) return new( Version( "corner_standR_trans_alert_2_A", 2 ), "exposed_aim_5", AimSet.Stand, Version( "corner_standR_trans_A_2_alert", 2 ), spot.Yaw - 50 );
				return new( Version( "corner_standR_trans_alert_2_B", 3 ), "exposed_aim_5", AimSet.Stand, Version( "corner_standR_trans_B_2_alert", 3 ), spot.Yaw );
			case CoverKind.Right:
				return off < -31 ? new( "CornerCrR_trans_alert_2_A", "exposed_crouch_aim_5", AimSet.Crouch, "CornerCrR_trans_A_2_alert", spot.Yaw - 45 )
					: new( "CornerCrR_trans_alert_2_B", "exposed_crouch_aim_5", AimSet.Crouch, "CornerCrR_trans_B_2_alert", spot.Yaw );
			case CoverKind.Stand:
				return new( "coverstand_hide_2_aim", "exposed_aim_5", AimSet.Stand, "coverstand_aim_2_hide", spot.Yaw );
			default:
				// over the top crouching if that clears it, and standing for someone above
				var kneeling = spot.Position - spot.Forward * 16 + Vector3.Up * 42;
				bool above = Rotation.LookAt( at - kneeling ).Pitch() < -5;
				if ( above || !Clear( kneeling, at, Enemy ?? GameObject ) ) return new( "covercrouch_hide_2_stand", "exposed_aim_5", AimSet.Stand, "covercrouch_stand_2_hide", spot.Yaw );
				return new( "covercrouch_hide_2_aim", "covercrouch_aim5", AimSet.CoverCrouch, "covercrouch_aim_2_hide", spot.Yaw );
		}
	}

	/// <summary>
	/// Comes out of cover far enough to shoot, and goes back in when he is under too much fire, has nobody to shoot at or an
	/// empty gun, or has been out long enough. He may also come out to fire at where his enemy was, or to wait for him.
	/// </summary>
	IEnumerator StepOut( CoverSpot spot, bool atMemory, float most = 0 )
	{
		if ( _foe is not { } foe ) yield break;
		var stand = ChooseStand( spot, foe.Visible ? EyeOf( foe.Who ) : foe.At + Vector3.Up * 50 );
		bool low = _crouched;
		yield return Do( stand.Out, 0.15f, rate: 1.15f );
		_yaw = stand.Yaw;
		_aimReach = 45;
		Pose( stand.Pose, stand.Aim, breathes: true );

		float began = Time.Now, check = began + Game.Random.Float( 0.5f, 1.25f );
		float longest = most > 0 ? most : Game.Random.Float( 3, 9 );
		bool waits = most > 0 && !atMemory;
		float quiet = Game.Random.Float( 0.8f, 2 );
		while ( _foe is { } now )
		{
			AllowFire( atMemory );
			if ( Empty || Suppressed && Time.Now - began > 0.8f ) break;
			if ( !spot.Faces( now.At ) || EnemyVisible && EnemyDistance < 160 ) break;
			if ( MathF.Abs( YawOff( now.At ) ) > 62 ) break;
			float unseen = EnemyVisible ? 0 : Time.Now - MathF.Max( now.Seen, began );
			if ( most <= 0 && unseen > quiet ) break;
			if ( Time.Now - began > longest && !(waits && EnemyVisible) ) break;
			if ( waits && EnemyVisible ) { waits = false; longest = Time.Now - began + Game.Random.Float( 2, 5 ); }
			if ( Time.Now > check )
			{
				check = Time.Now + Game.Random.Float( 0.5f, 1.25f );
				// someone who cannot shoot back is to be rushed
				if ( now.Who.GetComponent<IWNpc>() is { } other && other._flashedUntil > Time.Now && Lead is null ) { _charging = Time.Now + 8; break; }
			}
			yield return null;
		}
		StopShooting();
		_crouched = low;
		yield return Do( stand.Back, 0.15f, rate: 1.2f, end: new Transform( spot.Position, Rotation.FromYaw( spot.HideYaw ) ) );
		_crouched = low;
		HideIdle();
	}
}
