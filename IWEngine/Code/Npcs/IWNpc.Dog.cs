using System.Collections;

namespace IWEngine;

public sealed partial class IWNpc
{
	/// <summary>How near a dog has to be to leap at someone, and how far off it stops following them.</summary>
	const float DogReach = 110;
	const float DogBite = 50;
	float _nextLeap;

	/// <summary>The game's attack dogs run straight at who they are after and leap at them, again and again.</summary>
	IEnumerator LiveAsDog()
	{
		while ( true )
		{
			if ( _foe is not { } foe )
			{
				if ( Lead is { } lead && lead.WorldPosition.Distance( WorldPosition ) > LeadRadius && Scene.NavMesh.GetClosestPoint( lead.WorldPosition, 128 ) is { } beside )
					yield return DogRun( beside, 100, () => _foe is not null );
				Pose( "german_shepherd_idle", blend: 0.3f );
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
			string anim = MathF.Abs( off ) < 45 ? "german_shepherd_run_start" : MathF.Abs( off ) > 135 ? off > 0 ? "german_shepherd_run_start_180_L" : "german_shepherd_run_start_180_R" : off > 0 ? "german_shepherd_run_start_L" : "german_shepherd_run_start_R";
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
		yield return Do( !EnemyVisible ? "german_shepherd_attackidle_growl" : Any( "german_shepherd_attackidle", "german_shepherd_attackidle_bark", "german_shepherd_attackidle_growl" ), 0.2f, turns: false );
	}

	/// <summary>Leaps at someone, turning after them for the first of it, and bites if they are still there.</summary>
	IEnumerator Leap( Contact foe )
	{
		Plant();
		_said.Clear();
		_bit = false;
		if ( Body.Play( "german_shepherd_run_attack", 0.1f, again: true ) is null ) { yield return 0.5f; yield break; }
		Body.TakeMotion();
		_turnHeld = true;
		try
		{
			while ( !Body.ActionDone )
			{
				yield return null;
				if ( foe.Who.IsValid() && !_said.Contains( "stop_tracking" ) ) Face( BodyYaw + Math.Clamp( YawOff( foe.Who.WorldPosition ), -600 * Time.Delta, 600 * Time.Delta ) );
				var (move, yaw) = Body.TakeMotion();
				// it fetches up against who it leaps at
				if ( foe.Who.IsValid() && foe.Who.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) < 36 && move.x > 0 ) move = default;
				Slide( WorldPosition + WorldRotation * move );
				if ( _said.Contains( "dog_melee" ) && !_bit && Body.Playing == "german_shepherd_run_attack" )
				{
					// a miss carries it past, and round again
					float off = foe.Who.IsValid() ? YawOff( foe.Who.WorldPosition ) : 0;
					yield return Do( MathF.Abs( off ) < 90 ? "german_shepherd_attack_player_miss" : off > 0 ? "german_shepherd_attack_player_miss_turnL" : "german_shepherd_attack_player_miss_turnR", 0.1f );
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
		Strike( foe, foe.Player ? DogBite / PlayerShare * 0.4f : DogBite * 2, null );
	}

	IEnumerator DogPain()
	{
		_noPainUntil = Time.Now + 2;
		if ( Body.Gait == Gait.Dog ) yield return Do( "german_shepherd_run_pain", 0.1f );
	}

	IEnumerator DogFlashed()
	{
		while ( Time.Now < _flashedUntil ) yield return Do( "german_shepherd_run_flashbang", 0.2f );
		_flashedUntil = 0;
	}

	/// <summary>A dog has no ragdoll in the game: it lies as its animation leaves it, and stays a while.</summary>
	/// <summary>A dog has no limp body, only the animation of its death, which one killed in the air waits for the ground with.</summary>
	IEnumerator DogDeath( bool falls = false )
	{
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
		Body.Play( "german_shepherd_death_front", 0.1f, again: true );
		Body.TakeMotion();
		while ( !Body.ActionDone )
		{
			yield return null;
			Slide( WorldPosition + WorldRotation * Body.TakeMotion().Move );
		}
		float gone = Time.Now + 20;
		while ( Time.Now < gone ) yield return null;
	}
}
