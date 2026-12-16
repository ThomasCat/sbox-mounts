using System.Collections;

namespace IWEngine;

public sealed partial class IWNpc
{
	/// <summary>How near a dog has to be to leap at someone, and how far off it stops following them.</summary>
	const float DogReach = 110;
	const float DogBite = 50;
	/// <summary>What a player takes of a hellhound's 100.</summary>
	const float HoundBite = 40;
	float _nextLeap;

	/// <summary>World at War's hellhounds have the same animations as dogs do, under another name.</summary>
	string Hound( string what ) => Undead
		? First( "zombie_dog_" + what, "zombie_dog_" + what.Replace( "attack_player_miss", "run_attack_miss" ), "german_shepherd_" + what )
		: "german_shepherd_" + what;

	/// <summary>The game's attack dogs run straight at who they are after and leap at them, again and again.</summary>
	IEnumerator LiveAsDog()
	{
		if ( Undead ) Body.OwnGait = Hound( "run" );
		while ( true )
		{
			if ( _foe is not { } foe )
			{
				if ( Lead is { } lead && lead.WorldPosition.Distance( WorldPosition ) > LeadRadius && Scene.NavMesh.GetClosestPoint( lead.WorldPosition, 128 ) is { } beside )
					yield return DogRun( beside, 100, () => _foe is not null );
				Pose( Hound( "idle" ), blend: 0.3f );
				yield return null;
				continue;
			}
			if ( EnemyDistance > DogReach )
			{
				if ( Scene.NavMesh.GetClosestPoint( foe.At, 128 ) is not { } ground ) { yield return DogIdle(); continue; }
				var was = foe.At;
				yield return DogRun( ground, DogReach * 0.75f, () => _foe != foe || EnemyDistance < DogReach && EnemyVisible || foe.At.Distance( was ) > 48 );
				if ( !_arrived && _planted ) yield return DogIdle();
				continue;
			}
			if ( Time.Now < _nextLeap || !EnemyVisible ) { yield return DogIdle(); continue; }
			yield return Leap( foe );
		}
	}

	/// <summary>Runs, beginning with a turn on the spot if where it is going is not ahead.</summary>
	IEnumerator DogRun( Vector3 target, float stop, Func<bool> quit )
	{
		if ( _planted && Scene.NavMesh.GetSimplePath( WorldPosition, target ) is { Count: > 1 } path && Length( path ) > 150 )
		{
			float off = YawOff( Bend( path, 60 ) );
			string anim = MathF.Abs( off ) < 45 ? Hound( "run_start" ) : MathF.Abs( off ) > 135 ? off > 0 ? Hound( "run_start_180_L" ) : Hound( "run_start_180_R" ) : off > 0 ? Hound( "run_start_L" ) : Hound( "run_start_R" );
			yield return Do( anim, 0.1f );
		}
		yield return Go( target, stop, quit, ends: false );
		// it keeps running while there is more to run to
		if ( _foe is not null && EnemyDistance > DogReach && _agent.Velocity.Length > 100 ) yield break;
		Plant();
	}

	IEnumerator DogIdle()
	{
		if ( _foe is { } foe ) _yaw = YawTo( foe.At );
		// it only growls at someone it cannot see
		yield return Do( !EnemyVisible ? Hound( "attackidle_growl" ) : Any( Hound( "attackidle" ), Hound( "attackidle_bark" ), Hound( "attackidle_growl" ) ), 0.2f, turns: false );
	}

	/// <summary>Leaps at someone, turning after them for the first of it, and bites if they are still there.</summary>
	IEnumerator Leap( Contact foe )
	{
		Plant();
		_said.Clear();
		_bit = false;
		if ( Body.Play( Hound( "run_attack" ), 0.1f, again: true ) is null ) { yield return 0.5f; yield break; }
		Body.TakeMotion();
		_turnHeld = true;
		try
		{
			while ( !Body.ActionDone )
			{
				yield return null;
				if ( foe.Who.IsValid() && !_said.Contains( "stop_tracking" ) ) Face( BodyYaw + Math.Clamp( YawOff( foe.Who.WorldPosition ), -600 * Time.Delta, 600 * Time.Delta ) );
				var (move, yaw) = Body.TakeMotion();
				// the hellhounds' leap goes nowhere by itself
				if ( Undead && Body.ActionTime < 0.6f ) move = Vector3.Forward * 240 * Time.Delta;
				// it fetches up against who it leaps at
				if ( foe.Who.IsValid() && foe.Who.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) < 36 && move.x > 0 ) move = default;
				Slide( WorldPosition + WorldRotation * move );
				if ( _said.Contains( "dog_melee" ) && !_bit && Body.Playing == Hound( "run_attack" ) )
				{
					// a miss carries it past, and round again
					float off = foe.Who.IsValid() ? YawOff( foe.Who.WorldPosition ) : 0;
					yield return Do( MathF.Abs( off ) < 90 ? Hound( "attack_player_miss" ) : off > 0 ? Hound( "attack_player_miss_turnL" ) : Hound( "attack_player_miss_turnR" ), 0.1f );
					break;
				}
			}
		}
		finally
		{
			_turnHeld = false;
			_yaw = BodyYaw;
		}
		_nextLeap = Time.Now + 0.5f;
	}

	bool _bit;

	void Bite()
	{
		if ( !IsDog || _foe is not { } foe || !foe.Who.IsValid() ) return;
		var to = foe.Who.WorldPosition - WorldPosition;
		if ( to.WithZ( 0 ).Length > DogReach || MathF.Abs( to.z ) > 64 || MathF.Abs( YawOff( foe.Who.WorldPosition ) ) > 60 ) return;
		_bit = true;
		Strike( foe, foe.Player ? (Undead ? HoundBite : DogBite * 0.4f) / PlayerShare : DogBite * 2, null );
	}

	IEnumerator DogPain()
	{
		_noPainUntil = Time.Now + 2;
		if ( Body.Gait == Gait.Dog ) yield return Do( Hound( "run_pain" ), 0.1f );
	}

	IEnumerator DogFlashed()
	{
		while ( Time.Now < _flashedUntil ) yield return Do( Hound( "run_flashbang" ), 0.2f );
		_flashedUntil = 0;
	}

	/// <summary>A dog has no ragdoll in the game: it lies as its animation leaves it, and stays a while.</summary>
	/// <summary>A dog has no limp body, only the animation of its death, which one killed in the air waits for the ground with.</summary>
	IEnumerator DogDeath( DamageInfo damage, bool falls = false )
	{
		var dead = GetComponent<T4.WawDead>();
		if ( dead.IsValid() ) dead.Eyeless = true;
		if ( dead.IsValid() && dead.Burns && !damage.Tags.Has( "shock" ) )
		{
			BlowUp( WorldPosition );
			yield break;
		}
		if ( falls && GetComponent<Rigidbody>() is { } body )
		{
			float until = Time.Now + 6;
			do yield return null;
			while ( Time.Now < until && (PhysicsCarrier.IsValid() || !Solid( WorldPosition + Vector3.Up * 8, WorldPosition - Vector3.Up * 6 ).Run().Hit) );
			body.MotionEnabled = false;
		}
		foreach ( var collider in GetComponentsInChildren<Collider>() ) collider.Enabled = false;
		Plant();
		_said.Clear();
		float from = MathX.DeltaDegrees( 0, HitYaw( damage, damage.Attacker ) );
		var fall = !Undead ? "death_front" : damage.Tags.Has( "shock" ) ? "tesla_death_" + "abcde"[Game.Random.Int( 0, 4 )]
			: MathF.Abs( from ) < 45 ? "death_front" : MathF.Abs( from ) > 135 ? "death_hit_back" : from > 0 ? "death_hit_left" : "death_hit_right";
		Body.Play( Hound( fall ), 0.1f, again: true );
		Body.TakeMotion();
		while ( !Body.ActionDone )
		{
			yield return null;
			Slide( WorldPosition + WorldRotation * Body.TakeMotion().Move );
		}
		float gone = Time.Now + 20;
		while ( Time.Now < gone ) yield return null;
	}

	/// <summary>A hellhound that burns leaves nothing behind.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void BlowUp( Vector3 at )
	{
		if ( Body.IsValid() && Body.Renderer.IsValid() ) Body.Renderer.Enabled = false;
		if ( Application.IsDedicatedServer || ContentMount is not { } mount ) return;
		IWFx.Play( Scene, mount, "maps/zombie/fx_zombie_dog_explosion", new Transform( at ) );
		mount.PlaySound( "zombie_dog_death", at + Vector3.Up * 16 );
	}
}
