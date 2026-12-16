using IWEngine.IW4;

namespace IWEngine.IW3;

/// <summary>
/// Call of Duty 4's UAV, which is only ever heard of and never seen: for half a minute whoever called for it has everyone
/// else on their radar. Calling for another starts the time again (useRadarItem in _hardpoints.gsc).
/// </summary>
[Title( "Call of Duty 4 UAV" ), Hide]
public sealed class Cod4Uav : Mw2Streak
{
	const float UpTime = 30;

	TimeSince _up;

	internal static void Call( Scene scene, GameObject caller, Vector3 at )
	{
		foreach ( var old in scene.GetAllComponents<Cod4Uav>().Where( u => u.Caller == caller ).ToList() ) old.GameObject.Destroy();
		Make<Cod4Uav>( scene, caller, "UAV", new Transform( at ), u => u.GameIdent = "cod4" );
	}

	protected override void OnStart()
	{
		_up = 0;
		if ( Application.IsDedicatedServer ) return;
		Announce( this, "ouruavonline" );
		Mw2Radar.Ensure( Scene );
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && (_up > UpTime || !Caller.IsValid()) ) GameObject.Destroy();
	}

	/// <summary>The announcer tells whoever called something in, and the others if there is a line for them.</summary>
	internal static void Announce( Mw2Streak streak, string mine, string others = null )
	{
		if ( Application.IsDedicatedServer || (streak.Mine ? mine : others) is not { } line ) return;
		streak.Content?.PlayAll( (Cod4MapInfo.Of( streak.Scene )?.Voice ?? "US_1mc_") + line, streak.GameSounds );
	}
}
