using IWEngine.IW4;

namespace IWEngine.IW3;

/// <summary>
/// Call of Duty 4's airstrike: three jets one after another, each letting go a cluster bomb that opens short of the place and
/// strikes on past it. The numbers are those of doArtillery, callStrike and callStrike_bombEffect in _hardpoints.gsc.
/// </summary>
[Title( "Call of Duty 4 Airstrike" ), Hide]
public sealed class Cod4Airstrike : Mw2Streak
{
	/// <summary>How far round the mark on the map is dangerous.</summary>
	internal const float MarkRadius = 450 * 1.2f;

	/// <summary>From how far off the jets come, how high and how fast.</summary>
	const float From = 24000, Height = 850, Speed = 7000;
	/// <summary>Each bomb goes off as its jet is this far past the place, and is let go a second before.</summary>
	const float BombPast = 1500, BombFall = 1, BombSpeed = Speed / 1.5f, Gravity = 800;
	/// <summary>The time before the jets set out, and after that until another can be called in.</summary>
	const float Warning = 2, After = 8.5f;
	const int Strikes = 12;

	[Property] public Vector3 Target { get; set; }
	[Property] public float Yaw { get; set; }

	readonly List<(float Time, Action What)> _due = [];
	TimeSince _began;

	internal static void Call( Scene scene, GameObject caller, Vector3 at )
	{
		var target = StreakWorld.Ground( scene, at, out _ );
		Make<Cod4Airstrike>( scene, caller, "Airstrike", new Transform( target ), s => (s.GameIdent, s.Target, s.Yaw) = ("cod4", target, BestWay( scene, target )) );
	}

	static SceneTrace Line( Scene scene, Vector3 from, Vector3 to ) =>
		scene.Trace.Ray( from, to ).WithoutTags( "trigger", "playerclip", "bulletclip", "debris", "player", "playercontroller", "npc", StreakWorld.Tag );

	/// <summary>The way in that is clearest of the level's buildings, looking up from the place.</summary>
	static float BestWay( Scene scene, Vector3 target )
	{
		const int looks = 15;
		var from = target + Vector3.Up * 64;
		float best = Game.Random.Float( 0, 360 ), most = 0;
		var open = new List<float>();
		for ( int i = 0; i < looks; i++ )
		{
			float yaw = (i + Game.Random.Float( 0, 1 )) / looks * 360;
			var tr = Line( scene, from, from + Rotation.From( -25, yaw + 180, 0 ).Forward * 1500 ).Run();
			float clear = !tr.Hit || StreakWorld.IsSky( tr ) ? 1 : tr.Fraction;
			if ( clear >= 1 ) open.Add( yaw );
			if ( clear > most ) (most, best) = (clear, yaw);
		}
		return open.Count > 0 ? open[Game.Random.Int( 0, open.Count - 1 )] : best;
	}

	void At( float time, Action what ) => _due.Add( (time, what) );

	protected override void OnStart()
	{
		Cod4Uav.Announce( this, "friendlyair" );
		if ( !Networking.IsHost ) return;
		_began = 0;
		float second = Warning + Game.Random.Float( 1.5f, 2.5f ), third = second + Game.Random.Float( 1.5f, 2.5f );
		At( Warning, () => Jet( 500 ) );
		At( second, () => Jet( 200 ) );
		At( third, () => Jet( 200 ) );
		// the script counts from the last jet
		At( third + After, () => { } );
	}

	void Jet( float higher )
	{
		var way = Rotation.FromYaw( Yaw ).Forward;
		// under the sky of a level that is not one of the game's
		float height = MathF.Min( Target.z + Height + Game.Random.Float( 0, higher ), StreakWorld.Ceiling( Scene, Target ) - 50 );
		var over = (Target + new Vector3( Game.Random.Float( -100, 100 ), Game.Random.Float( -100, 100 ), 0 )).WithZ( height );
		Mw2Flyby.Send( Scene, Caller, "vehicle_mig29_desert", over, Yaw, From, From, Speed, f =>
		{
			f.GameIdent = GameIdent;
			(f.EngineSound, f.NearSound) = ("veh_mig29_dist_loop", "veh_mig29_close_loop");
			(f.TrailEffect, f.TrailBones, f.WingEffect) = ("fire/jet_afterburner", "tag_engine_right,tag_engine_left", "smoke/jet_contrail");
		} );

		float drop = (float)_began + (From + BombPast) / Speed - BombFall;
		var let = over + way * (BombPast - BombFall * Speed);
		At( drop, () =>
		{
			Hear( "veh_mig29_sonic_boom", let );
			Mw2Bomb.Drop( Scene, Caller, let, way * BombSpeed, BombFall, GameIdent );
		} );
		// it falls without tipping over, so what opens still points the way it was let go
		var opens = let + way * BombSpeed * BombFall + Vector3.Down * Gravity * BombFall * BombFall / 2;
		At( drop + BombFall + 0.05f, () => GoOff( "explosions/clusterbomb", null, opens, way, 0, 0, 0, 0 ) );
		for ( int i = 0; i < Strikes; i++ )
		{
			int n = i;
			At( drop + BombFall + 0.55f + 0.05f * n, () => Strike( opens, n ) );
		}
	}

	void Strike( Vector3 from, int n )
	{
		const float steep = 55, shallow = 5;
		var way = Rotation.From( steep - (steep - shallow) / Strikes * n, Yaw + Game.Random.Float( -5, 5 ), 0 ).Forward;
		var tr = Line( Scene, from, from + way * 10000 ).Run();
		if ( !tr.Hit || StreakWorld.IsSky( tr ) ) return;
		if ( n % 3 == 0 ) GoOff( null, "artillery_impact", tr.EndPosition, tr.Normal, 0.7f, 0.75f, 1000, 0 );
		StreakWorld.Blast( this, Caller, tr.EndPosition + Vector3.Up * 16, 512, 200, 30 );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		float now = _began;
		// what is due may add more
		var ready = _due.Where( d => d.Time <= now ).OrderBy( d => d.Time ).ToList();
		if ( ready.Count > 0 )
		{
			_due.RemoveAll( d => d.Time <= now );
			foreach ( var (_, what) in ready ) what();
		}
		if ( _due.Count == 0 ) GameObject.Destroy();
	}
}
