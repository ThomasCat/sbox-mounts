using IW4.Formats;

namespace IW4;

public sealed partial class Mw2Npc
{
	/// <summary>What the game has bullets do to a player on its normal setting: a hundred for every two hundred and seventy five.</summary>
	const float PlayerShare = 100f / 275f;
	/// <summary>What one of his bullets takes from a player.</summary>
	float HurtsPlayer => (Numbers is { PlayerDamage: > 0 } numbers ? numbers.PlayerDamage : 50) * PlayerShare;

	/// <summary>Whether he may fire when he has his gun on someone, and whether also where he last saw them.</summary>
	bool _mayFire, _atMemory;
	int _burst;
	float _nextBurst, _nextShot, _missUntil;
	/// <summary>How far he can bring his gun round without turning his body, and the way it points when he does not.</summary>
	float _aimReach = 45;
	bool _aimed;

	WeaponData _numbers;
	string _numbersOf;

	/// <summary>
	/// What the campaign has for the gun he holds: how well its soldiers shoot it and what it does to a player, which the
	/// multiplayer game's own say nothing of.
	/// </summary>
	WeaponData Numbers
	{
		get
		{
			if ( Gun?.WeaponName is not { } name ) return null;
			if ( _numbersOf != name ) (_numbersOf, _numbers) = (name, ContentMount?.CampaignData( name ));
			return _numbers;
		}
	}

	bool Empty => Gun is { } gun && gun.Clip1 <= 0;
	float Loaded => Gun is { ClipMaxSize: > 0 } gun ? gun.Clip1 / (float)gun.ClipMaxSize : 1;
	bool Pistol => GunData?.Class == WeaponClass.Pistol;
	bool Shotgun => GunData?.Class == WeaponClass.Spread;
	bool Automatic => GunData?.Fire == WeaponFire.FullAuto;

	void StopShooting()
	{
		_burst = 0;
		_mayFire = _atMemory = false;
		_sprays = false;
		if ( Body.IsValid() ) Body.StopFiring();
	}

	void AllowFire( bool atMemory = false )
	{
		_mayFire = true;
		_atMemory = atMemory;
	}

	Vector3? ShootAt => _foe is not { } foe ? null : foe.Visible ? EyeOf( foe.Who ) : _atMemory || Time.Now - foe.Seen < 1 ? foe.At + Vector3.Up * 50 : null;

	/// <summary>Where his bullets come from: the gun, unless it is poked through something.</summary>
	Vector3 MuzzlePoint()
	{
		var eye = Eye;
		if ( Gun is not { } gun || !gun.TryGetMuzzle( out var muzzle ) ) return eye;
		return Clear( eye, muzzle.Position, GameObject ) ? muzzle.Position : eye;
	}

	/// <summary>Brings the gun round on to who he is after, no faster than ten degrees in a twentieth of a second.</summary>
	void TrackAim()
	{
		_aimed = false;
		if ( Body.Aim == AimSet.None || IsDog ) return;
		float pitch = 0, yaw = 0;
		bool at = false;
		if ( (ShootAt ?? (_foe is { } foe ? foe.At + Vector3.Up * 50 : null)) is { } target )
		{
			var from = Body.TryGetBone( "tag_weapon_right", out var gun ) ? gun.Position : Eye;
			// up close the gun is nearly at them, and the eye makes the steadier judge
			if ( from.Distance( target ) < 100 ) from = WorldPosition + Vector3.Up * (Eye.z - WorldPosition.z);
			var way = Rotation.LookAt( target - from );
			yaw = MathX.DeltaDegrees( BodyYaw + Body.GunYaw, way.Yaw() );
			pitch = MathX.DeltaDegrees( 0, way.Pitch() );
			at = MathF.Abs( yaw ) <= _aimReach + 5;
			yaw = Math.Clamp( yaw, -_aimReach, _aimReach );
			pitch = Math.Clamp( pitch, -50, 50 );
		}
		float step = 200 * Time.Delta;
		Body.AimPitch = Body.AimPitch.Approach( pitch, step );
		Body.AimYaw = Body.AimYaw.Approach( yaw, step );
		_aimed = at && MathF.Abs( Body.AimPitch - pitch ) < 8 && MathF.Abs( Body.AimYaw - yaw ) < 8;
	}

	/// <summary>Seeing a player, he misses for a moment, the longer the further off they are.</summary>
	void StartMissing( Contact contact )
	{
		if ( contact.Player ) _missUntil = Time.Now + 0.05f + WorldPosition.Distance( contact.Who.WorldPosition ) * 0.0001f;
	}

	enum Firing { Single, Semi, Burst, FastBurst, Full }

	Firing Style( float distance )
	{
		if ( Shotgun || Pistol || GunData?.BoltAction == true ) return Firing.Single;
		if ( GunData?.Class == WeaponClass.MachineGun ) return Firing.Full;
		if ( !Automatic ) return distance < 1600 ? Firing.Semi : Firing.Single;
		if ( distance < 300 ) return Firing.Full;
		if ( distance < 900 ) return Firing.FastBurst;
		if ( distance < 1600 ) return Faction == Sandbox.Npcs.Factions.Ally && Game.Random.Float() < 0.5f ? Firing.Semi : Firing.Burst;
		return Firing.Single;
	}

	static readonly int[] Semis = [1, 2, 2, 3, 3, 4, 4, 4, 4, 5, 5, 5], Bursts = [1, 2, 2, 2, 3, 3, 3, 3, 4, 4, 5], Fasts = [2, 3, 3, 3, 4, 4, 4, 5, 5];

	int CountFor( Firing style ) => style switch
	{
		Firing.Semi => Semis[Game.Random.Int( 0, Semis.Length - 1 )],
		Firing.Burst => Bursts[Game.Random.Int( 0, Bursts.Length - 1 )],
		Firing.FastBurst => Fasts[Game.Random.Int( 0, Fasts.Length - 1 )],
		Firing.Full => Game.Random.Float() switch { < 0.3f => Game.Random.Int( 2, 5 ), < 0.8f => Game.Random.Int( 6, 11 ), _ => Game.Random.Int( 12, 19 ) },
		_ => 1,
	};

	/// <summary>Fires in bursts while his gun is on his enemy, the length of them by how far off he is.</summary>
	void Shoot()
	{
		if ( !_mayFire || !Gun.IsValid() || Empty || _flashedUntil > Time.Now || ShootAt is not { } target )
		{
			if ( _burst > 0 ) EndBurst();
			return;
		}
		if ( !_aimed ) return;
		float distance = WorldPosition.Distance( target );
		if ( _burst <= 0 )
		{
			if ( Time.Now < _nextBurst ) return;
			if ( FriendInTheWay( target ) ) { _nextBurst = Time.Now + 0.3f; return; }
			_style = Style( distance );
			_burst = Math.Min( CountFor( _style ), Gun.Clip1 );
			if ( _style >= Firing.Burst && _burst > 1 ) Body.Fire( KickAnim( true ), 0.1f / MathF.Max( GunData.FireTime, 0.04f ), true );
		}
		if ( Time.Now < _nextShot ) return;
		FireOne( target, distance );
		// a rifle fired a round at a time is not fired as fast as it can be
		_nextShot = Time.Now + (_style == Firing.Semi ? MathF.Max( Gun.PrimaryDelay, Game.Random.Float( 0.17f, 0.4f ) ) : _style == Firing.Burst ? Gun.PrimaryDelay * 1.25f : Gun.PrimaryDelay);
		if ( --_burst <= 0 ) EndBurst();
	}

	Firing _style;

	void EndBurst()
	{
		_burst = 0;
		Body.StopFiring();
		_nextBurst = Time.Now + (Pistol ? Game.Random.Float( 0.15f, 0.55f ) : Shotgun ? Game.Random.Float( 1, 1.7f ) : _style is Firing.FastBurst or Firing.Full ? Game.Random.Float( 0.1f, 0.35f ) : Game.Random.Float( 0.4f, 0.9f ));
	}

	string KickAnim( bool many )
	{
		bool low = Body.Aim is AimSet.Crouch or AimSet.CoverCrouch;
		if ( many ) return low ? "exposed_crouch_shoot_auto_v2" : Body.Aim is AimSet.LeanLeft ? "CornerStndL_lean_auto" : Body.Aim is AimSet.LeanRight ? "CornerStndR_lean_auto" : "exposed_shoot_auto_v2";
		if ( Pistol ) return "pistol_stand_fire_A";
		if ( Shotgun ) return low ? "shotgun_crouch_fire" : "shotgun_stand_fire_1A";
		return low ? "exposed_crouch_shoot_semi1" : Body.Aim is AimSet.LeanLeft ? "CornerStndL_lean_fire" : Body.Aim is AimSet.LeanRight ? "CornerStndR_lean_fire" : "exposed_shoot_semi1";
	}

	bool FriendInTheWay( Vector3 target )
	{
		var from = Eye;
		var tr = Scene.Trace.Ray( from, target ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playerclip" ).Radius( 4 ).Run();
		return tr.Hit && tr.GameObject?.Root is { } hit && hit != Enemy && (hit.GetComponent<Sandbox.Npcs.BaseNpc>() is not null || hit.GetComponent<PlayerController>() is not null) && GetDisposition( hit ) != Sandbox.Npcs.Disposition.Hostile;
	}

	/// <summary>
	/// One bullet, as the game decides it: first whether it is to hit at all, by the gun, the distance, how much of them
	/// shows and how they move, and then where it goes to do so.
	/// </summary>
	void FireOne( Vector3 target, float distance )
	{
		if ( _foe is not { } foe ) return;
		float chance = Chance( foe, distance );
		bool hits = foe.Visible && Time.Now >= _missUntil && !(foe.Player && Battle.Spared( foe.Who )) && Game.Random.Float() < chance;
		var muzzle = MuzzlePoint();
		Vector3 at;
		if ( hits ) at = target - Vector3.Up * Game.Random.Float( 0, 30 ) + Vector3.Random * 2;
		else
		{
			var across = Rotation.LookAt( target - muzzle );
			int side = Game.Random.Float() < 0.5f ? -1 : 1;
			at = foe.Player
				? target + across.Left * side * Game.Random.Float( 14, 24 ) - Vector3.Up * Game.Random.Float( 0, 44 )
				: target + across.Left * side * (Game.Random.Float( 20, 64 ) + 10 * (1 - chance)) + Vector3.Up * Game.Random.Float( -22, 22 );
		}
		float before = foe.Player ? HealthOf( foe.Who ) : 0;
		Gun.FireFrom( new Ray( muzzle, (at - muzzle).Normal ), HurtsPlayer );
		if ( foe.Player && foe.Who.IsValid() && HealthOf( foe.Who ) is var after && before - after >= 10 )
			Battle.Spare( foe.Who, after > 20 ? 0.35f : before > 20 ? 0.5f : 0.3f );
		if ( _style < Firing.Burst || _burst <= 1 ) Body.Fire( KickAnim( false ) );
	}

	static float HealthOf( GameObject who ) => who.GetComponent<Component.IDamageable>()?.Health ?? 0;

	float Chance( Contact foe, float distance )
	{
		float chance = 1;
		// the weapon's own line of how well it does by distance
		if ( Numbers?.AccuracyGraphs[foe.Player ? 1 : 0] is { Length: > 1 } graph ) chance *= Along( graph, distance / 4000 );
		else chance *= Math.Clamp( 1 - distance / 4000, 0.05f, 1 );
		if ( Nav?.IsMoving == true ) chance *= 0.5f;
		if ( foe.Who.GetComponent<PlayerController>() is { } player )
		{
			if ( player.IsDucking ) chance *= 0.75f;
			var across = Rotation.LookAt( (foe.At - WorldPosition).WithZ( 0 ) ).Left;
			chance *= Math.Clamp( 1 - MathF.Abs( player.Velocity.Dot( across ) ) / 250, 0.1f, 1 );
		}
		return chance * Exposure( foe );
	}

	/// <summary>The height of a line at a place along it. The line is given as pairs of a place and a height.</summary>
	static float Along( float[] graph, float x )
	{
		if ( x <= graph[0] ) return graph[1];
		for ( int i = 2; i + 1 < graph.Length; i += 2 )
			if ( x <= graph[i] ) return MathX.Lerp( graph[i - 1], graph[i + 1], (x - graph[i - 2]) / MathF.Max( graph[i] - graph[i - 2], 0.0001f ) );
		return graph[^1];
	}

	/// <summary>A bullet fired by an animation, without looking: it goes the way the gun happens to point, or near enough to worry someone.</summary>
	void Spray()
	{
		if ( !Gun.IsValid() || Empty ) return;
		var way = Gun.TryGetMuzzle( out var muzzle ) ? muzzle.Rotation : WorldRotation;
		var from = Gun.TryGetMuzzle( out _ ) ? muzzle.Position : Eye;
		if ( _foe is { } foe && _dying is null )
		{
			var to = Rotation.LookAt( foe.At + Vector3.Up * 50 - from );
			if ( to.Forward.Angle( way.Forward ) < 40 ) way = to;
		}
		way *= Rotation.From( Game.Random.Float( -4, 4 ), Game.Random.Float( -5, 5 ), 0 );
		Gun.FireFrom( new Ray( from, way.Forward ), HurtsPlayer );
	}

	// ---- reloading -------------------------------------------------------------------------------------------

	/// <summary>Reloads with the animation given, by the notes in it.</summary>
	System.Collections.IEnumerator Reload( string anim )
	{
		if ( !Gun.IsValid() ) yield break;
		StopShooting();
		if ( Game.Random.Float() < 0.5f ) Call( "inform_reloading_generic", 5 );
		HearReload();
		yield return Do( anim, turns: false );
		Gun?.Refill();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void HearReload() => Gun?.PlayRole( "reload" );

	string StandReload() => Pistol ? "pistol_stand_reload_A" : Shotgun ? (_crouched ? "shotgun_crouch_reload" : "shotgun_stand_reload_A") : _crouched ? "exposed_crouch_reload" : Game.Random.FromArray( new[] { "exposed_reload", "exposed_reloadb" } );
}
