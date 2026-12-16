namespace IWEngine.T4;

/// <summary>
/// What a player can't walk through but reaches through, in the levels whose machines stand behind brushes of it: a press
/// that lands on it goes on to the machine behind.
/// </summary>
[Title( "World at War Clip Reach" ), Category( "Call of Duty" ), Hide]
public sealed class WawReach : Component, Component.IPressable
{
	const float Reach = 130;

	IPressable _behind;

	IPressable Behind( IPressable.Event e )
	{
		var player = e.Source as PlayerController ?? e.Source?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() ) return null;
		var ray = e.Ray ?? new Ray( player.EyePosition, player.EyeAngles.Forward );
		foreach ( var hit in Scene.Trace.Ray( ray, Reach ).IgnoreGameObjectHierarchy( player.GameObject ).HitTriggers().RunAll() )
		{
			if ( hit.GameObject?.GetComponent<WawUse>() is { } use && ((IPressable)use).CanPress( e ) ) return use;
			// on past other clips and triggers, but not through a wall
			if ( hit.GameObject?.GetComponent<WawReach>() is null && hit.Collider is { IsTrigger: false } ) return null;
		}
		return null;
	}

	bool IPressable.CanPress( IPressable.Event e ) => Behind( e ) is not null;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Behind( e )?.GetTooltip( e );
	bool IPressable.Press( IPressable.Event e ) => (_behind = Behind( e ))?.Press( e ) == true;
	bool IPressable.Pressing( IPressable.Event e ) => Behind( e ) is { } behind && behind == _behind && behind.Pressing( e );
	void IPressable.Release( IPressable.Event e ) => _behind = null;
}
