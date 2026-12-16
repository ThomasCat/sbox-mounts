using IWEngine.Formats;

namespace IWEngine;

/// <summary>A mine that waits for whoever comes near, leaps up at them, and goes off in the air.</summary>
public sealed partial class IWGrenade
{
	bool _leaping;

	void WatchAbout( LeapData leap )
	{
		if ( _blow is not null || _lain < leap.ArmTime || _looked < 0.1f ) return;
		_looked = 0;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) Look( player.GameObject );
		foreach ( var npc in Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() ) Look( npc.GameObject );

		void Look( GameObject who )
		{
			if ( who == Thrower || _blow is not null ) return;
			var offset = who.WorldPosition - WorldPosition;
			if ( offset.WithZ( 0 ).Length > leap.Radius || MathF.Abs( offset.z ) > leap.Height ) return;
			HearLeap();
			_ = LeapUp( leap );
			BlowIn( leap.Delay + leap.Time, Thrower );
		}
	}

	async Task LeapUp( LeapData leap )
	{
		await Task.DelaySeconds( leap.Delay );
		if ( !IsValid || _gone ) return;
		_leaping = true;
		_still = false;
		_velocity = Vector3.Up * leap.Speed;
		ShowLeap();
	}

	void Rise( float dt )
	{
		var next = WorldPosition + _velocity * dt;
		if ( Path( WorldPosition + Vector3.Up, next ).Run() is { Hit: true, StartedSolid: false } ) _velocity = Vector3.Zero;
		else WorldPosition = next;
		_velocity += Vector3.Down * Gravity * dt;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void HearLeap()
	{
		if ( Thrown?.Leap is { } leap ) ContentMount?.PlaySound( leap.Sound, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowLeap()
	{
		if ( !Application.IsDedicatedServer && Thrown?.Leap is { } leap ) IWFx.Play( Scene, ContentMount, leap.Trail, WorldTransform, GameObject );
	}
}
