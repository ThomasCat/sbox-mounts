using IWEngine.T4;
using System.Collections;

namespace IWEngine;

// How World at War's dead get in: up to a window, its boards off one after another, and over the sill.
public sealed partial class IWNpc
{
	/// <summary>The board it is tearing at, which comes off where the animation has it.</summary>
	(WawBarrier Barrier, int Board)? _tearing;
	float _nextLook;
	WawBarrier _window;

	static readonly string[]
		ClimbsWalking = ["ai_zombie_traverse_v1", "ai_zombie_traverse_v2"],
		ClimbsRunning = ["ai_zombie_traverse_v5"],
		ClimbsSprinting = ["ai_zombie_traverse_v6", "ai_zombie_traverse_v7"],
		ClimbsCrawling = ["ai_zombie_traverse_crawl_v1", "ai_zombie_traverse_v4"];

	void TearBoard()
	{
		if ( _tearing is not var (barrier, board) ) return;
		_tearing = null;
		if ( barrier.IsValid() && !_gone ) barrier.Tear( board );
	}

	/// <summary>The window it has to come in by to get to someone, or null if it can walk there or there is none.</summary>
	WawBarrier WayIn( Contact foe )
	{
		if ( Time.Now < _nextLook ) return _window.IsValid() ? _window : null;
		_nextLook = Time.Now + Game.Random.Float( 0.8f, 1.2f );
		_window = null;
		if ( Scene.NavMesh.GetClosestPoint( foe.At, 256 ) is { } ground
			&& (Scene.NavMesh.GetSimplePath( WorldPosition, ground ) is not { Count: > 1 } path || path[^1].Distance( ground ) > 48) )
			_window = WawBarrier.Between( this, foe.At );
		return _window;
	}

	/// <summary>Tears a window open (tear_into_building) and climbs in.</summary>
	IEnumerator BreakIn( WawBarrier barrier, Contact foe )
	{
		bool Over() => !barrier.IsValid() || Distracted || _foe != foe || Reachable( foe.Who );
		int place = barrier.Claim( this );
		if ( place < 0 )
		{
			// those behind wait their turn
			if ( WorldPosition.Distance( barrier.WorldPosition ) > 120 ) yield return Go( barrier.WorldPosition, 100, Over );
			yield return Linger( Game.Random.Float( 0.4f, 1 ) );
			yield break;
		}
		try
		{
			while ( !Over() && !barrier.Open )
			{
				var stand = barrier.StandAt( place );
				if ( WorldPosition.WithZ( 0 ).Distance( stand.WithZ( 0 ) ) > 14 )
				{
					yield return Go( Scene.NavMesh.GetClosestPoint( stand, 48 ) ?? stand, 8, () => Over() || barrier.Open );
					if ( !_arrived && !barrier.Open )
					{
						yield return Linger( 0.5f );
						yield break;
					}
				}
				if ( Over() || barrier.Nearest( WorldPosition ) is not var (board, number, at) ) break;
				var facing = Rotation.FromYaw( barrier.WorldRotation.Yaw() );
				var name = number is >= 1 and <= 6 ? $"ai_zombie_boardtear_{(Crawls ? "crawl_" : "")}{"mrl"[place]}_{number}"
					: Crawls ? Any( "ai_zombie_attack_crawl", "ai_zombie_attack_crawl_lunge" )
					: at.z - WorldPosition.z > 70 ? "ai_zombie_door_tear_high" : at.z - WorldPosition.z < 40 ? "ai_zombie_door_tear_low" : Any( "ai_zombie_door_tear_left", "ai_zombie_door_tear_right" );
				_tearing = (barrier, board);
				Groan();
				yield return Do( name, 0.2f, end: new Transform( Scene.NavMesh.GetClosestPoint( stand, 48 ) ?? stand, facing ) );
				if ( Body.Playing != name ) yield return 0.5f;
				// one whose animation says nothing of it has it off by its end
				TearBoard();
			}
			if ( Over() || !barrier.Open ) yield break;
			yield return ClimbIn( barrier );
		}
		finally
		{
			_tearing = null;
			if ( barrier.IsValid() ) barrier.Leave( this );
		}
	}

	/// <summary>Whether the way it walks has come to a window, which it climbs through its own way.</summary>
	WawBarrier AtWindow() => IsZombie && _agent.IsValid() && _agent.CurrentLinkTraversal is { LinkComponent: { } link } && link.IsValid() ? link.GetComponentInParent<WawBarrier>() : null;

	/// <summary>Climbs over a sill, as far as the animation goes, and comes down on the floor inside.</summary>
	IEnumerator ClimbIn( WawBarrier barrier )
	{
		Plant();
		if ( _agent.IsValid() && _agent.IsTraversingLink ) _agent.CompleteLinkTraversal();
		// one at a time fits through
		for ( float waited = 0; barrier.Climber.IsValid() && barrier.Climber != this && barrier.Climber.Health > 0 && waited < 6; waited += 0.2f ) yield return Linger( 0.2f );
		barrier.Climber = this;
		try
		{
			var name = Any( Crawls ? ClimbsCrawling : _haste switch { Haste.Walk => ClimbsWalking, Haste.Run => ClimbsRunning, _ => ClimbsSprinting } );
			if ( Body.Play( name, 0.2f, again: true ) is not { } clip ) yield break;
			(Body.Aim, Body.Breathes) = (AimSet.None, false);
			var (start, yaw) = (WorldPosition, BodyYaw);
			float along = Rotation.LookAt( (barrier.WayTo - barrier.WayFrom).WithZ( 0 ) ).Yaw();
			var turn = Rotation.FromYaw( along );
			var (whole, _) = clip.WholeMotion;
			var from = barrier.WayFrom.WithZ( start.z );
			var landing = from + turn * whole.WithZ( 0 );
			var floor = Scene.Trace.Ray( landing.WithZ( barrier.WayTo.z + 24 ), landing.WithZ( barrier.WayTo.z - 160 ) ).WithoutTags( "player", "npc", "debris", "playerclip", "trigger" ).Run();
			landing = floor.Hit && !floor.StartedSolid ? floor.HitPosition : barrier.WayTo;
			_turnHeld = true;
			while ( true )
			{
				yield return null;
				float at = Body.Playing == name ? Body.ActionTime : clip.Length;
				float share = clip.Length > 0 ? Math.Clamp( at / clip.Length, 0, 1 ) : 1;
				var place = from + turn * clip.Motion( at ).Move;
				// eased onto the line from where it stood, and onto the floor where it comes down
				place += (start - from).WithZ( 0 ) * (1 - MathF.Min( 1, share * 3 ));
				place += (landing - (from + turn * whole)) * share * share;
				WorldPosition = place;
				Face( yaw + MathX.DeltaDegrees( yaw, along ) * MathF.Min( 1, share * 4 ) );
				if ( Body.ActionDone || Body.Playing != name ) break;
			}
			WorldPosition = landing;
			_window = null;
			_nextLook = 0;
		}
		finally
		{
			_turnHeld = false;
			_yaw = BodyYaw;
			if ( barrier.IsValid() && barrier.Climber == this ) barrier.Climber = null;
		}
	}
}
