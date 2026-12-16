using IWEngine.Formats;

namespace IWEngine.IW3;

/// <summary>A place on a helicopter's way, and how the level has it get there and wait.</summary>
readonly record struct Waypoint( Vector3 At, float Speed, float Quicken, float Wait, float Yaw );

/// <summary>What a level has for Call of Duty 4's helicopter, and who speaks to the players there.</summary>
[Title( "Call of Duty 4 Map Info" ), Category( "Call of Duty 4" ), Icon( "map" )]
public sealed class Cod4MapInfo : Component
{
	/// <summary>Every way's points end to end: the ways in, the round, and the way down for one that is crashing.</summary>
	[Property] public List<Vector3> Points { get; set; } = [];
	/// <summary>For each point its speed and how fast it is got to, in miles an hour, the wait there, and the way it is faced.</summary>
	[Property] public List<Vector4> Manner { get; set; } = [];
	/// <summary>How many points each way has. The last two are the round's and the way down's.</summary>
	[Property] public List<int> Lengths { get; set; } = [];
	/// <summary>How the names of the announcer's lines begin.</summary>
	[Property] public string Voice { get; set; } = "US_1mc_";

	internal static Cod4MapInfo Of( Scene scene ) => scene.GetAllComponents<Cod4MapInfo>().FirstOrDefault();

	internal static void Build( Zone zone, List<Dictionary<string, string>> entities )
	{
		var byName = entities.Where( e => !string.IsNullOrEmpty( e.GetValueOrDefault( "targetname" ) ) ).ToLookup( e => e["targetname"], StringComparer.OrdinalIgnoreCase );
		if ( !byName["heli_start"].Any() || byName["heli_loop_start"].FirstOrDefault() is not { } loop ) return;
		static float Number( Dictionary<string, string> e, string key ) => MapLoader.Floats( e.GetValueOrDefault( key ), 1 ) is { } v ? v[0] : 0;

		var info = new GameObject( true, "helicopter ways" ).AddComponent<Cod4MapInfo>();
		// what is named only points at where the way begins
		void Add( Dictionary<string, string> pointer )
		{
			var seen = new HashSet<Dictionary<string, string>> { pointer };
			int count = 0;
			for ( var e = pointer; e?.GetValueOrDefault( "target" ) is { Length: > 0 } next; )
			{
				e = byName[next].FirstOrDefault();
				if ( e is null || !seen.Add( e ) || MapLoader.Floats( e.GetValueOrDefault( "origin" ), 3 ) is not { } at ) break;
				info.Points.Add( ModelBuild.ToVector( at ) );
				info.Manner.Add( new Vector4( Number( e, "script_airspeed" ), Number( e, "script_accel" ), Number( e, "script_delay" ), (MapLoader.Floats( e.GetValueOrDefault( "angles" ), 3 ) ?? [0, 0, 0])[1] ) );
				count++;
			}
			info.Lengths.Add( count );
		}
		foreach ( var start in byName["heli_start"] ) Add( start );
		Add( loop );
		if ( byName["heli_crash_start"].FirstOrDefault() is { } crash ) Add( crash ); else info.Lengths.Add( 0 );

		// the level's own script says which side the players are on
		var script = zone.ReadRawFile( $"maps/mp/{zone.Name}.gsc" );
		if ( script?.Contains( "game[\"allies\"] = \"sas\"", StringComparison.OrdinalIgnoreCase ) == true ) info.Voice = "UK_1mc_";
	}

	List<Waypoint> Way( int index )
	{
		int from = Lengths.Take( index ).Sum();
		return Enumerable.Range( from, Lengths[index] ).Select( i => new Waypoint( Points[i], Manner[i].x, Manner[i].y, Manner[i].z, Manner[i].w ) ).ToList();
	}

	internal List<Waypoint> RandomWayIn() => Way( Game.Random.Int( 0, Lengths.Count - 3 ) );
	internal List<Waypoint> Round => Way( Lengths.Count - 2 );
	internal List<Waypoint> WayDown => Way( Lengths.Count - 1 );
}
