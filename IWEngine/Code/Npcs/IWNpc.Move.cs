using Sandbox.Npcs.Layers;
using System.Collections;

namespace IWEngine;

public sealed partial class IWNpc
{
	bool _planted;

	/// <summary>Stops where he is, with nothing moving him but his animations.</summary>
	void Plant()
	{
		if ( Body.Gait != Gait.None ) Body.Gait = Gait.None;
		Body.GunYaw = 0;
		if ( _planted ) return;
		_planted = true;
		Nav?.Stop();
		if ( _agent.IsValid() ) _agent.UpdatePosition = false;
		_yaw = BodyYaw;
	}

	void Unplant()
	{
		if ( !_planted && _agent.IsValid() && _agent.UpdatePosition ) return;
		_planted = false;
		if ( !_agent.IsValid() ) return;
		_agent.SetAgentPosition( WorldPosition );
		_agent.UpdatePosition = true;
	}

	/// <summary>Whether the last run got to where it was going.</summary>
	bool _arrived;

	/// <summary>
	/// Runs or walks somewhere, shooting on the way if there is someone to shoot that the run lets him. It starts with the
	/// animation for setting off that way, and is given up when the test given says so.
	/// </summary>
	IEnumerator Go( Vector3 target, float stop = 12, Func<bool> quit = null, bool calm = false, bool ends = true )
	{
		_arrived = false;
		if ( WorldPosition.WithZ( 0 ).Distance( target.WithZ( 0 ) ) <= stop && MathF.Abs( WorldPosition.z - target.z ) < 40 ) { _arrived = true; yield break; }
		var path = Scene.NavMesh.GetSimplePath( WorldPosition, target );
		if ( path is not { Count: > 1 } ) yield break;
		float length = Length( path );
		if ( _planted && !IsDog && !IsZombie && !calm && length > 110 ) yield return SetOff( Bend( path, 60 ) - WorldPosition );
		_crouched = false;

		Unplant();
		_turnHeld = true;
		_aimReach = 45;
		AllowFire();
		float stuck = 0, speed = 0;
		var last = WorldPosition;
		float nextPath = 0;
		try
		{
			while ( true )
			{
				float left = WorldPosition.WithZ( 0 ).Distance( target.WithZ( 0 ) );
				if ( left <= stop && MathF.Abs( WorldPosition.z - target.z ) < 48 ) { _arrived = true; break; }
				if ( quit?.Invoke() == true ) break;

				var velocity = _agent.Velocity.WithZ( 0 );
				var gait = ChooseGait( velocity, left, calm, out float facing );
				Body.Gait = gait;
				Body.Aim = IsDog || IsZombie || calm || !EnemyVisible ? AimSet.None : AimSet.Run;
				Body.Breathes = false;
				float want = Body.GaitSpeed( gait );
				if ( gait == Gait.Run && Backing ) want *= 0.7f;
				if ( MathF.Abs( want - speed ) > 1 || Time.Now > nextPath )
				{
					speed = want;
					nextPath = Time.Now + 1;
					Nav.MoveTo( target, MathF.Min( stop, 8 ), speed );
				}
				if ( gait == Gait.Own ) _agent.MaxSpeed = MathF.Max( Body.OwnPace, 5 );
				if ( velocity.Length > (gait == Gait.Own ? 8 : 20) )
				{
					float off = MathX.DeltaDegrees( BodyYaw, facing ), step = 540 * Time.Delta;
					Face( MathF.Abs( off ) < step ? facing : BodyYaw + MathF.Sign( off ) * step );
				}
				_yaw = BodyYaw;

				stuck = WorldPosition.Distance( last ) < 20 * Time.Delta ? stuck + Time.Delta : 0;
				last = WorldPosition;
				if ( stuck > 1.2f || Nav.Status == MovementLayer.MovementStatus.Failed && stuck > 0.3f ) break;
				yield return null;
			}
		}
		finally
		{
			_turnHeld = false;
			Backing = false;
			StopShooting();
			if ( ends && Body.IsValid() ) Plant();
		}
	}

	static float Length( List<Vector3> path )
	{
		float length = 0;
		for ( int i = 1; i < path.Count; i++ ) length += path[i].Distance( path[i - 1] );
		return length;
	}

	/// <summary>The place a way along a path.</summary>
	static Vector3 Bend( List<Vector3> path, float along )
	{
		for ( int i = 1; i < path.Count; i++ )
		{
			float leg = path[i].Distance( path[i - 1] );
			if ( leg >= along ) return path[i - 1] + (path[i] - path[i - 1]).Normal * along;
			along -= leg;
		}
		return path[^1];
	}

	/// <summary>Whether he is running backwards from who he is shooting at.</summary>
	bool Backing;

	/// <summary>
	/// How to run: shooting forward or to a side if his enemy is in front of the way he goes and the gun can be brought to
	/// bear, backwards if he is going straight away from him, and flat out with the gun down if there is nobody to shoot.
	/// </summary>
	Gait ChooseGait( Vector3 velocity, float left, bool calm, out float facing )
	{
		facing = velocity.Length > 20 ? Rotation.LookAt( velocity ).Yaw() : BodyYaw;
		Backing = false;
		float gun = 0;
		var gait = Gait.Run;
		if ( IsZombie ) gait = Gait.Own;
		else if ( IsDog ) gait = Gait.Dog;
		else if ( calm ) gait = left > 260 ? Gait.Run : Gait.Walk;
		else if ( EnemyVisible && !Empty && !Shotgun && !Pistol )
		{
			float off = MathX.DeltaDegrees( facing, YawTo( _foe.At ) );
			if ( MathF.Abs( off ) <= 75 && EnemyDistance < 1500 ) (gait, gun) = (Gait.RunAndGun, Math.Clamp( off, -60, 60 ));
			else if ( MathF.Abs( off ) > 135 && EnemyDistance < 700 ) { Backing = true; facing = YawTo( _foe.At ); }
		}
		else if ( !EnemyVisible && left > 500 ) gait = Gait.Sprint;
		Body.GunYaw = Body.GunYaw.Approach( gun, 240 * Time.Delta );
		return gait;
	}

	// ---- setting off ---------------------------------------------------------------------------------------------

	static readonly string[] StandStarts = ["stand_2_run_F_2", "stand_2_run_L", "stand_2_run_R", "stand_2_run_180_med", "stand_2_run_180l"];
	static readonly string[] CrouchStarts = ["crouch_2run_F", "crouch_2run_L", "crouch_2run_R", "crouch_2run_180"];

	/// <summary>The cover he is setting off from, when he has already taken another to go to.</summary>
	CoverSpot _leaving;

	/// <summary>Starts into a run with the animation that turns him nearest to the way he is going.</summary>
	IEnumerator SetOff( Vector3 way )
	{
		float yaw = Rotation.LookAt( way.WithZ( 0 ) ).Yaw();
		var anims = (_leaving ?? Spot) is { } spot && WorldPosition.Distance( spot.Position ) < 40 ? Exits( spot, _crouched ) : _crouched ? CrouchStarts : StandStarts;
		string best = null;
		float least = 50;
		foreach ( var name in anims )
		{
			if ( Body.Clip( name ) is not { } clip ) continue;
			var (move, turn) = clip.WholeMotion;
			float off = MathF.Abs( MathX.DeltaDegrees( BodyYaw + turn, yaw ) );
			if ( off >= least ) continue;
			var end = WorldPosition + WorldRotation * move;
			if ( Solid( WorldPosition + Vector3.Up * 36, end + Vector3.Up * 36 ).Radius( 8 ).Run().Hit ) continue;
			(least, best) = (off, name);
		}
		if ( best is not null ) yield return Do( best, until: "code_move" );
	}

	// ---- cover's own ways in and out -------------------------------------------------------------------------------

	static string[] Ways( string stem, params string[] ends ) => [.. ends.Select( e => stem + e )];

	static readonly string[]
		LeftIn = Ways( "corner_standL_trans_IN_", "1", "2", "3", "4", "6", "7", "8" ), RightIn = Ways( "corner_standR_trans_IN_", "1", "2", "3", "4", "6", "8", "9" ),
		LeftOut = Ways( "corner_standL_trans_OUT_", "1", "2", "3", "4", "6", "7", "8" ), RightOut = Ways( "corner_standR_trans_OUT_", "1", "2", "3", "4", "6", "8", "9" ),
		LowLeftIn = Ways( "CornerCrL_trans_IN_", "ML", "M", "MR", "L", "R", "F", "MF" ), LowRightIn = Ways( "CornerCrR_trans_IN_", "ML", "M", "MR", "L", "R", "F", "MF" ),
		LowLeftOut = Ways( "CornerCrL_trans_OUT_", "ML", "M", "MR", "L", "R", "F", "MF" ), LowRightOut = Ways( "CornerCrR_trans_OUT_", "ML", "M", "MR", "L", "R", "F", "MF" ),
		WallIn = Ways( "covercrouch_run_in_", "ML", "M", "MR", "L", "R" ), WallOut = Ways( "covercrouch_run_out_", "ML", "M", "MR", "L", "R" ),
		HighIn = Ways( "coverstand_trans_IN_", "ML", "M", "MR", "L", "R" ), HighOut = Ways( "coverstand_trans_OUT_", "ML", "M", "MR", "L", "R" );

	static string[] Entries( CoverSpot spot, bool low ) => spot.Kind switch { CoverKind.Left => low ? LowLeftIn : LeftIn, CoverKind.Right => low ? LowRightIn : RightIn, CoverKind.Stand => HighIn, _ => WallIn };
	static string[] Exits( CoverSpot spot, bool low ) => spot.Kind switch { CoverKind.Left => low ? LowLeftOut : LeftOut, CoverKind.Right => low ? LowRightOut : RightOut, CoverKind.Stand => HighOut, _ => WallOut };

	/// <summary>
	/// Runs to a place in cover and into it. The animations for getting into cover each start a way off and facing some way,
	/// so the one is picked that begins nearest to how he will be coming, and he runs to where it begins.
	/// </summary>
	IEnumerator GoToCover( CoverSpot spot, bool low, CoverSpot from, Func<bool> quit )
	{
		_arrived = false;
		_leaving = from;
		var path = Scene.NavMesh.GetSimplePath( WorldPosition, spot.Position );
		if ( path is not { Count: > 1 } ) yield break;
		string best = null;
		var start = spot.Position;
		float total = Length( path );
		if ( total > 120 )
		{
			var before = Bend( path, MathF.Max( 0, total - 260 ) );
			float least = 45;
			foreach ( var name in Entries( spot, low ) )
			{
				if ( Body.Clip( name ) is not { } clip ) continue;
				var (move, turn) = clip.WholeMotion;
				float facing = spot.HideYaw - turn;
				var begins = spot.Position - Rotation.FromYaw( facing ) * move;
				if ( begins.Distance( WorldPosition ) < 30 || total < move.Length + 20 ) continue;
				float off = MathF.Abs( MathX.DeltaDegrees( facing, Rotation.LookAt( (begins - before).WithZ( 0 ) ).Yaw() ) );
				if ( off >= least ) continue;
				if ( Scene.NavMesh.GetClosestPoint( begins, 24 ) is not { } ground || ground.WithZ( 0 ).Distance( begins.WithZ( 0 ) ) > 8 ) continue;
				if ( Solid( ground + Vector3.Up * 40, spot.Position + Vector3.Up * 40 ).Run().Hit ) continue;
				(least, best, start) = (off, name, ground);
			}
		}
		var end = new Transform( spot.Position, Rotation.FromYaw( spot.HideYaw ) );
		yield return Go( start, best is null ? 14 : 18, quit, ends: best is null );
		_leaving = null;
		if ( !_arrived )
		{
			Plant();
			yield break;
		}
		if ( best is not null ) yield return Do( best, 0.25f, end: end );
		else yield return Settle( end );
		_crouched = low || spot.Kind == CoverKind.Crouch;
	}

	/// <summary>Steps the last little way to a place and turns to face as he should there.</summary>
	IEnumerator Settle( Transform to )
	{
		Plant();
		var from = WorldPosition;
		float began = Time.Now;
		_yaw = to.Rotation.Yaw();
		while ( Time.Now - began < 0.3f )
		{
			Slide( Vector3.Lerp( from, to.Position, (Time.Now - began) / 0.3f ), true );
			yield return null;
		}
		Slide( to.Position, true );
	}
}
