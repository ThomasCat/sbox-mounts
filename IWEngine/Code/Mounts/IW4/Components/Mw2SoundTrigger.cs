namespace IWEngine.IW4;

public enum TriggerKind { MetalDetector, Copier, MotionLight, CreakyBoard }

/// <summary>
/// Something in a level that sounds when a player is in it, worked as the game's script works it
/// (common_scripts/_dynamic_world.gsc). Everyone works it out for themselves from where the players are.
/// </summary>
[Title( "Modern Warfare 2 Sound Trigger" ), Category( "Modern Warfare 2" ), Icon( "sensors" )]
public sealed class Mw2SoundTrigger : Component
{
	[Property] public TriggerKind Kind { get; set; }
	/// <summary>The level's zone.</summary>
	[Property] public string Map { get; set; }
	/// <summary>The size of the box that sets it off, about where this is.</summary>
	[Property] public Vector3 Size { get; set; }
	/// <summary>Where its sound comes from.</summary>
	[Property] public Vector3 SoundAt { get; set; }
	/// <summary>For a metal detector: where its two lights flash.</summary>
	[Property] public bool HasLights { get; set; }
	[Property] public Vector3 FirstLight { get; set; }
	[Property] public Vector3 SecondLight { get; set; }

	/// <summary>Seconds between a detector's alarms, which the campaign has more often, and between a copier's copies.</summary>
	const float AlarmInterval = 7, CampaignAlarmInterval = 2, CopyInterval = 3;
	/// <summary>How fast a player moves, in units a second, for a light to notice, and how long it stays on.</summary>
	const float NoticedSpeed = 100, LightTime = 10;
	/// <summary>How near its trigger a copier is.</summary>
	const float CopierReach = 128;

	readonly HashSet<PlayerController> _inside = [];
	readonly Dictionary<PlayerController, Vector3> _last = [];
	TimeUntil _next, _lightsOff;
	bool _lit, _lookedForCopier;
	IWDestructible _copier;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Mw2Mount.Current is not { } mount ) return;

		var box = BBox.FromPositionAndSize( WorldPosition, Size );
		bool entered = false, left = false, moved = false;
		_inside.RemoveWhere( p => !p.IsValid() );
		foreach ( var player in Scene.GetAll<PlayerController>() )
		{
			var feet = player.WorldPosition;
			float radius = player.BodyRadius;
			if ( !box.Overlaps( new BBox( feet - new Vector3( radius, radius, 0 ), feet + new Vector3( radius, radius, player.CurrentHeight ) ) ) )
			{
				left |= _inside.Remove( player );
				_last.Remove( player );
				continue;
			}
			entered |= _inside.Add( player );
			if ( _last.TryGetValue( player, out var last ) ) moved |= feet.Distance( last ) > NoticedSpeed * Time.Delta;
			_last[player] = feet;
		}

		switch ( Kind )
		{
			case TriggerKind.MetalDetector:
				// it goes on sounding for as long as someone stands in it, or an explosive lies there
				if ( !_next || _inside.Count == 0 && !Scene.GetAll<IWGrenade>().Any( g => box.Contains( g.WorldPosition ) ) ) return;
				_next = Map?.StartsWith( "mp_", StringComparison.OrdinalIgnoreCase ) == true ? AlarmInterval : CampaignAlarmInterval;
				mount.PlayAt( "alarm_metal_detector", Map, SoundAt );
				if ( !HasLights ) return;
				IWFx.Play( Scene, Mw2Mount.Current, "props/metal_detector_light", new Transform( FirstLight ) );
				IWFx.Play( Scene, Mw2Mount.Current, "props/metal_detector_light", new Transform( SecondLight ) );
				break;

			case TriggerKind.Copier:
				if ( !entered || !_next || CopierBroken() ) return;
				_next = CopyInterval;
				mount.PlayAt( "mach_copier_run", Map, SoundAt );
				break;

			case TriggerKind.MotionLight:
				if ( moved )
				{
					if ( !_lit ) mount.PlayAt( "switch_auto_lights_on", Map, SoundAt );
					_lit = true;
					_lightsOff = LightTime;
				}
				else if ( _lit && _lightsOff )
				{
					_lit = false;
					mount.PlayAt( "switch_auto_lights_off", Map, SoundAt );
				}
				break;

			case TriggerKind.CreakyBoard:
				if ( entered ) mount.PlayAt( "step_walk_plr_woodcreak_on", Map, SoundAt );
				else if ( left ) mount.PlayAt( "step_walk_plr_woodcreak_off", Map, SoundAt );
				break;
		}
	}

	/// <summary>Whether the copier by the trigger has been broken, which stops it copying.</summary>
	bool CopierBroken()
	{
		if ( !_lookedForCopier )
		{
			_lookedForCopier = true;
			_copier = Scene.GetAll<IWDestructible>()
				.Where( d => d.TypeName == "toy_copier" && d.WorldPosition.Distance( WorldPosition ) < CopierReach )
				.OrderBy( d => d.WorldPosition.Distance( WorldPosition ) ).FirstOrDefault();
			return _copier is { Damaged: true };
		}
		return _copier is not null && (!_copier.IsValid() || _copier.Damaged);
	}
}
