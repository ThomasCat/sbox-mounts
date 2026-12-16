using System.Collections;

namespace IWEngine;

public sealed partial class IWNpc
{
	/// <summary>How far from where they belong the game lets its soldiers go for cover, and friends from who leads them.</summary>
	const float HomeRadius = 2048, LeadRadius = 400, LeadFightRadius = 800;

	Vector3 _home;
	float _lastFight = float.NegativeInfinity;
	/// <summary>Until when he has had enough of waiting and goes for his enemy.</summary>
	float _charging;
	bool Charging => Time.Now < _charging;

	/// <summary>Who he keeps with, if he is a friend of the players.</summary>
	GameObject Lead
	{
		get
		{
			if ( !FollowsPlayer || !Ally ) return null;
			if ( Leader.IsValid() ) return Leader;
			GameObject nearest = null;
			float least = 4096;
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				if ( IsLiveTarget( player.GameObject ) && player.WorldPosition.Distance( WorldPosition ) is var d && d < least ) (least, nearest) = (d, player.GameObject);
			return nearest;
		}
	}

	/// <summary>The ground he may fight on: about his leader, about his enemy when he goes for him, or about where he was put.</summary>
	(Vector3 Middle, float Radius) Ground
	{
		get
		{
			if ( Lead is { } lead ) return (lead.WorldPosition, LeadFightRadius);
			if ( Charging && _foe is { } foe ) return (foe.At, 900);
			return (_home, HomeRadius);
		}
	}

	IEnumerator Live()
	{
		yield return Game.Random.Float( 0, 0.3f );
		while ( true )
		{
			if ( _foe is null ) yield return Calm();
			else
			{
				_lastFight = Time.Now;
				yield return Fight();
				_lastFight = Time.Now;
			}
			yield return null;
		}
	}

	// ---- nobody to fight ---------------------------------------------------------------------------

	void Guard() => Pose( _crouched ? "exposed_crouch_aim_5" : Pistol ? "pistol_stand_aim_5" : "exposed_aim_5", _crouched ? AimSet.Crouch : Pistol ? AimSet.Pistol : AimSet.Stand, breathes: true );

	IEnumerator Calm()
	{
		StopShooting();
		if ( Loaded < 0.5f && Gun.IsValid() ) yield return Reload( Spot is null ? StandReload() : HideAnim( "reload" ) ?? StandReload() );

		float twitch = Time.Now + Game.Random.Float( 4, 12 );
		while ( _foe is null )
		{
			if ( Lead is { } lead && lead.WorldPosition.Distance( WorldPosition ) > LeadRadius * (_planted ? 0.75f : 1) )
			{
				// to somewhere by his leader, not on top of him
				var beside = lead.WorldPosition + Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward * Game.Random.Float( 90, 190 );
				if ( Scene.NavMesh.GetClosestPoint( beside, 128 ) is { } ground )
				{
					LeaveCover();
					var was = lead.WorldPosition;
					yield return Go( ground, 30, () => _foe is not null || !lead.IsValid() || lead.WorldPosition.Distance( was ) > 300, calm: true );
					if ( !_arrived ) yield return 0.2f;
				}
				else yield return 0.5f;
				continue;
			}
			if ( Spot is not null && Time.Now - _lastFight < 8 ) { HideIdle(); yield return null; continue; }
			LeaveCover();
			if ( Time.Now - _lastFight < 12 )
			{
				// still on his guard
				Guard();
				yield return null;
				continue;
			}
			if ( _crouched ) yield return Stance( false );
			if ( Time.Now > twitch )
			{
				twitch = Time.Now + Game.Random.Float( 6, 16 );
				yield return Do( Game.Random.Float() < 0.5f ? "casual_stand_idle_twitch" : "casual_stand_idle_twitchB", 0.3f, turns: false );
			}
			Pose( "casual_stand_idle", blend: 0.4f );
			yield return null;
		}
	}

	// ---- someone to fight --------------------------------------------------------------------------

	float _nextCover;

	IEnumerator Fight()
	{
		bool moveUp = _moveUp;
		_moveUp = false;
		if ( !moveUp && Spot is { } held && WorldPosition.Distance( held.Position ) < 24 && Serves( held ) ) { yield return HoldCover( held ); yield break; }
		// with no time to go anywhere
		if ( EnemyVisible && EnemyDistance < 200 ) { LeaveCover(); yield return Exposed( 3 ); yield break; }

		if ( FindCover() is { } spot )
		{
			// the place he is in goes to him who finds it once he is out of it
			var from = Spot;
			TakeCover( spot );
			bool low = spot.Low || spot.Kind == CoverKind.Crouch || spot.Corner && Game.Random.Float() < 0.4f;
			if ( Ally && Game.Random.Float() < 0.3f ) Call( "order_action_coverme", 8 );
			float looked = Time.Now;
			yield return GoToCover( spot, low, from, () =>
			{
				if ( _foe is null ) return false;
				// somebody right in front of him is fought where he stands
				if ( EnemyVisible && EnemyDistance < 160 ) return true;
				if ( Time.Now - looked < 1 ) return false;
				looked = Time.Now;
				return !Serves( spot );
			} );
			if ( _arrived && Spot == spot ) yield return HoldCover( spot );
			else LeaveCover();
			yield break;
		}
		yield return Exposed( Game.Random.Float( 2, 4 ) );
	}

	/// <summary>Whether cover is still cover from who he fights, and still where he ought to be.</summary>
	bool Serves( CoverSpot spot )
	{
		if ( _foe is not { } foe ) return true;
		if ( !spot.Faces( foe.At ) ) return false;
		if ( foe.At.Distance( spot.Position ) < (spot.Corner ? 120 : 285) ) return false;
		var (middle, radius) = Ground;
		return spot.Position.Distance( middle ) < radius * 1.25f;
	}

	/// <summary>
	/// The best cover within reach, by the game's own weights: how near it is, whether it is at the distance his weapon likes,
	/// whether his enemy can be seen from it, and how squarely it faces him.
	/// </summary>
	CoverSpot FindCover()
	{
		if ( _foe is not { } foe || Data is not { } data ) return null;
		const float Reach = 1200;
		var (middle, radius) = Ground;
		var eye = foe.Visible ? EyeOf( foe.Who ) : foe.At + Vector3.Up * 60;
		var found = new List<(CoverSpot Spot, float Score)>();
		foreach ( var spot in Battle.Cover.Near( WorldPosition, Reach ) )
		{
			if ( spot.Owner.IsValid() && spot.Owner != this && spot.Owner.Spot == spot ) continue;
			if ( spot.Position.Distance( middle ) > radius || !Serves( spot ) ) continue;
			float off = WorldPosition.Distance( spot.Position );
			float range = spot.Position.Distance( foe.At );
			float score = 16 * (1 - off * off / (Reach * Reach));
			score += 4 * (range < data.EngageMin ? Falling( data.EngageMin - range, data.EngageMinFalloff ) : range > data.EngageMax ? Falling( range - data.EngageMax, data.EngageMaxFalloff ) : 1);
			score += spot.Corner && spot.Low ? 1 : 2;
			score += 4 * (1 - MathF.Abs( MathX.DeltaDegrees( spot.Yaw, Rotation.LookAt( (foe.At - spot.Position).WithZ( 0 ) ).Yaw() ) ) / 90);
			// a place further on is worth more to someone going forward
			if ( Charging ) score += 12 * Math.Clamp( 1 - range / MathF.Max( EnemyDistance, 1 ), -1, 1 );
			// another's place is too close to share
			foreach ( var soldier in Battle.Soldiers )
				if ( soldier != this && soldier.IsValid() && soldier.Spot is { } theirs && theirs.Position.Distance( spot.Position ) < 60 ) { score -= 100; break; }
			if ( score > -20 ) found.Add( (spot, score) );
		}
		found.Sort( ( a, b ) => b.Score.CompareTo( a.Score ) );
		CoverSpot best = null;
		float most = float.NegativeInfinity;
		for ( int i = 0; i < found.Count && i < 10; i++ )
		{
			var (spot, score) = found[i];
			if ( score + 8 <= most ) break;
			if ( !Battle.Cover.Hides( spot, eye ) ) continue;
			if ( Battle.Cover.Sees( spot, eye ) ) score += 8;
			if ( score <= most ) continue;
			if ( spot.Position.Distance( WorldPosition ) > 24 )
			{
				if ( Scene.NavMesh.GetSimplePath( WorldPosition, spot.Position ) is not { Count: > 1 } path || path[^1].Distance( spot.Position ) > 40 ) continue;
				float length = Length( path ), straight = WorldPosition.Distance( spot.Position );
				if ( length > 1600 || length > straight * 2.5f + 200 ) continue;
			}
			(most, best) = (score, spot);
		}
		return best;
	}

	static float Falling( float past, float falloff ) => falloff <= 0 ? 0 : Math.Clamp( 1 - past / falloff, 0, 1 );

	// ---- in the open -------------------------------------------------------------------------------

	/// <summary>Fights where he stands, for at least so long, until there is cover to go to or his enemy is out of sight.</summary>
	IEnumerator Exposed( float least )
	{
		float until = Time.Now + least, lost = Game.Random.Float( 2, 4 );
		while ( _foe is { } foe )
		{
			if ( Empty ) { yield return Reload( StandReload() ); continue; }
			if ( MayMelee() ) { yield return Melee(); continue; }

			// down for someone far off who is in plain sight, and up for someone close
			bool crouch = !Pistol && EnemyDistance > 600 && EnemyVisible && (GetVelocity( foe.Who ).Length < 100 || Suppressed);
			if ( crouch != _crouched && EnemyVisible && (crouch || EnemyDistance < 285) ) { StopShooting(); yield return Stance( crouch ); }

			float off = YawOff( foe.At );
			if ( MathF.Abs( off ) > (_crouched ? 45 : 35) ) { yield return TurnStep( off ); continue; }

			_aimReach = 45;
			Guard();
			AllowFire( UnseenFor < 2.5f );

			if ( (EnemyVisible ? EnemyDistance > 850 : EnemyDistance > 400) && MayThrow() )
			{
				if ( _crouched ) yield return Stance( false );
				yield return Throw( Game.Random.Float() < 0.5f ? "exposed_grenadethrowB" : "exposed_grenadethrowC" );
				continue;
			}

			if ( UnseenFor > lost )
			{
				StopShooting();
				if ( Loaded < 0.5f ) yield return Reload( StandReload() );
				if ( Time.Now > until && Game.Random.Float() < 0.6f && FindCover() is not null ) yield break;
				yield return Seek();
				yield break;
			}
			if ( Time.Now > until )
			{
				if ( FindCover() is not null ) yield break;
				if ( EnemyDistance > Data.EngageMax + Data.EngageMaxFalloff && Lead is null ) { yield return Seek(); yield break; }
				until = Time.Now + 1.5f;
			}
			yield return null;
		}
		StopShooting();
	}

	/// <summary>Turns on the spot by the animation that turns nearest to as far as he has to.</summary>
	IEnumerator TurnStep( float off )
	{
		StopShooting();
		char side = off > 0 ? 'L' : 'R';
		float by = MathF.Abs( off );
		string anim = _crouched ? off > 0 ? First( "exposed_crouch_turn_left", "exposed_crouch_turn_90_left" ) : First( "exposed_crouch_turn_right", "exposed_crouch_turn_90_right" )
			: by > 157 ? "exposed_tracking_turn180L" : $"exposed_tracking_turn{(by > 112 ? 135 : by > 67 ? 90 : 45)}{side}";
		float goal = BodyYaw + off;
		yield return Do( anim, 0.15f, rate: 1.4f );
		_yaw = goal;
	}

	/// <summary>Goes to where his enemy was last known to be, until he sees him again.</summary>
	IEnumerator Seek()
	{
		if ( _foe is not { } foe ) yield break;
		// a friend does not run off after someone
		if ( Lead is { } lead && foe.At.Distance( lead.WorldPosition ) > LeadFightRadius ) { yield return Wait( 1 ); yield break; }
		_charging = Time.Now + 12;
		if ( Game.Random.Float() < 0.5f ) Call( 6, "order_move_forward", "order_move_combat" );
		float began = Time.Now;
		if ( Scene.NavMesh.GetClosestPoint( foe.At, 256 ) is not { } ground ) { yield return Wait( 1 ); yield break; }
		yield return Go( ground, 60, () => _foe is null || EnemyVisible && Time.Now - began > 0.7f || Empty || Time.Now - began > 2.5f && Time.Now > _nextCover && Reconsider() );
		LeaveCover();
		if ( !_arrived && Time.Now - began < 0.2f ) yield return Wait( 1 );
		if ( !_arrived || EnemyVisible || _foe != foe ) yield break;
		// he is not there: look about for him
		foreach ( float turn in (float[])[90, -135] )
		{
			if ( EnemyVisible || _foe is null ) yield break;
			Guard();
			yield return TurnStep( turn );
			yield return Wait( 0.6f );
		}
		if ( !EnemyVisible && UnseenFor > Memory ) Forget( foe );
	}

	/// <summary>While going forward, whether there is cover nearer to his enemy to stop at.</summary>
	bool Reconsider()
	{
		_nextCover = Time.Now + 1;
		return FindCover() is { } spot && spot.Position.Distance( WorldPosition ) < 400;
	}

	/// <summary>Waits with his gun up.</summary>
	IEnumerator Wait( float time )
	{
		Guard();
		float until = Time.Now + time;
		while ( Time.Now < until && !EnemyVisible ) yield return null;
	}

	// ---- hand to hand ------------------------------------------------------------------------------

	const float MeleeRange = 64;
	float _nextMelee;
	bool _swings;

	bool MayMelee()
	{
		if ( Time.Now < _nextMelee || Pistol || !EnemyVisible || EnemyDistance > 200 || MathF.Abs( _foe.At.z - WorldPosition.z ) > 48 ) return false;
		if ( MathF.Abs( YawOff( _foe.At ) ) > 60 ) return false;
		// only one of them at a time, and with nothing between
		foreach ( var soldier in Battle.Soldiers )
			if ( soldier != this && soldier.IsValid() && soldier.Enemy == Enemy && soldier._swings ) return false;
		var to = _foe.At + (WorldPosition - _foe.At).WithZ( 0 ).Normal * 32;
		return !Solid( WorldPosition + Vector3.Up * 32, to + Vector3.Up * 32 ).Radius( 10 ).Run().Hit;
	}

	IEnumerator Melee()
	{
		StopShooting();
		if ( _crouched ) yield return Stance( false );
		Cry( "meleecharge" );
		_swings = true;
		try
		{
			if ( EnemyDistance > MeleeRange )
			{
				var foe = _foe;
				float began = Time.Now;
				_turnHeld = true;
				// at him at a run, for as long as it looks like working
				while ( _foe == foe && foe is not null && EnemyDistance > MeleeRange + 10 )
				{
					if ( Time.Now - began > 3 || !EnemyVisible ) { _nextMelee = Time.Now + 3; yield break; }
					Unplant();
					Body.Gait = Gait.Run;
					(Body.Aim, Body.Breathes) = (AimSet.None, false);
					Nav.MoveTo( foe.At, 24, Body.GaitSpeed( Gait.Run ) * 1.1f );
					Face( YawTo( foe.At ) );
					yield return null;
				}
				Plant();
				if ( _foe is null ) yield break;
			}
			else yield return Do( "stand_2_melee_1", 0.15f );
			Cry( "meleeattack" );
			Plant();
			_turnHeld = true;
			_said.Clear();
			Body.Play( "melee_1", 0.15f, again: true );
			(Body.Aim, Body.Breathes) = (AimSet.None, false);
			while ( !Body.ActionDone )
			{
				if ( _foe is not null ) Face( BodyYaw + Math.Clamp( YawOff( _foe.At ), -270 * Time.Delta, 270 * Time.Delta ) );
				// he goes on to the next blow only if there is still someone there to hit
				if ( _said.Remove( "stop" ) && (_foe is null || EnemyDistance > MeleeRange + 10) ) break;
				yield return null;
			}
			_nextMelee = Time.Now + 1;
		}
		finally
		{
			_swings = _turnHeld = false;
			_yaw = BodyYaw;
		}
	}

	/// <summary>The blow itself.</summary>
	void Swing()
	{
		if ( _foe is null || EnemyDistance > MeleeRange + 12 || MathF.Abs( YawOff( _foe.At ) ) > 60 ) return;
		Strike( _foe, GunData?.MeleeDamage > 0 ? GunData.MeleeDamage : 100, "melee_knife_hit_body" );
	}

	void Strike( Contact foe, float damage, string sound )
	{
		if ( foe.Player ) damage *= PlayerShare;
		var at = foe.Who.WorldPosition + Vector3.Up * 45;
		var hit = new DamageInfo { Damage = damage, Attacker = GameObject, Weapon = Weapon?.GameObject ?? GameObject, Origin = Eye, Position = at, Impulse = (at - Eye).Normal * 4000 };
		hit.Tags.Add( "melee" );
		foe.Who.GetComponentInChildren<Component.IDamageable>()?.OnDamage( hit );
		if ( sound is not null ) Body.Say( sound );
	}

	// ---- grenades ----------------------------------------------------------------------------------

	int _grenades;
	float _nextThrow;
	Vector3 _lob;
	bool _holdsGrenade;

	/// <summary>Whether a grenade can be thrown at his enemy now, and how, which is kept for when he lets go of it.</summary>
	bool MayThrow()
	{
		if ( _grenades <= 0 || Time.Now < _nextThrow || _foe is not { } foe || IsDog ) return false;
		_nextThrow = Time.Now + Game.Random.Float( 1, 2 );
		float range = EnemyDistance;
		if ( range < 200 || range > 1100 || UnseenFor > Memory || !Battle.MayThrow( Faction, foe.Player ) ) return false;
		// not among his own
		foreach ( var soldier in Battle.Soldiers )
			if ( soldier.IsValid() && soldier.SameSide( this ) && soldier.WorldPosition.Distance( foe.At ) < 256 ) return false;
		if ( Lead is { } lead && lead.WorldPosition.Distance( foe.At ) < 300 ) return false;
		return Arc( WorldPosition + Vector3.Up * 74 + WorldRotation.Forward * 30, foe.At + Vector3.Up * 8, out _lob );
	}

	/// <summary>The way to throw something from one place to land near another with nothing in between, low if it will go and high if not.</summary>
	bool Arc( Vector3 from, Vector3 to, out Vector3 velocity )
	{
		const float Gravity = 800;
		var flat = (to - from).WithZ( 0 );
		float x = flat.Length, z = to.z - from.z;
		velocity = default;
		foreach ( float degrees in (float[])[30, 45, 60] )
		{
			float angle = degrees.DegreeToRadian(), cos = MathF.Cos( angle );
			float under = 2 * cos * cos * (x * MathF.Tan( angle ) - z);
			if ( under <= 0 ) continue;
			float speed = MathF.Sqrt( Gravity * x * x / under );
			if ( speed > 1100 ) continue;
			var v = flat.Normal * speed * cos + Vector3.Up * speed * MathF.Sin( angle );
			float time = x / (speed * cos);
			var last = from;
			bool clear = true;
			// the last of it may fall short, against what he hides behind
			for ( int i = 1; i <= 9 && clear; i++ )
			{
				float t = time * i / 10;
				var next = from + v * t + Vector3.Down * Gravity * t * t / 2;
				clear = !Solid( last, next ).Run().Hit;
				last = next;
			}
			if ( !clear ) continue;
			velocity = v;
			return true;
		}
		return false;
	}

	IEnumerator Throw( string anim )
	{
		if ( _foe is null ) yield break;
		StopShooting();
		Battle.Threw( Faction, _foe.Player );
		_grenades--;
		_nextThrow = Time.Now + Game.Random.Float( 8, 16 );
		_holdsGrenade = true;
		Call( 3, "inform_attack_grenade", "order_action_grenade" );
		if ( Spot is null ) _yaw = YawTo( _foe.At );
		yield return Do( anim, 0.2f, turns: false );
		_holdsGrenade = false;
	}

	/// <summary>The grenade leaves his hand, if he still has it: one who is killed first drops it at his feet.</summary>
	void LetGo( bool dropped = false )
	{
		if ( !_holdsGrenade ) return;
		_holdsGrenade = false;
		if ( ContentMount?.GetWeaponInfo( "frag_grenade_mp" ) is not { Data.Thrown: not null } frag ) return;
		ContentMount.ReadyThrown( frag.Data.Thrown );
		var from = Body.TryGetBone( "tag_inhand", out var hand ) && Clear( Eye, hand.Position, GameObject ) ? hand.Position : Eye;
		var way = _lob;
		if ( dropped ) way = Vector3.Random.WithZ( 0.5f ) * 60;
		else if ( _foe is { } foe && Arc( from, foe.At + Vector3.Up * 8, out var better ) ) way = better;
		IWGrenade.Throw( Scene, GameIdent, frag, GameObject, from, way, frag.Data.Thrown.Fuse > 0 ? frag.Data.Thrown.Fuse : 3.5f );
	}
}
