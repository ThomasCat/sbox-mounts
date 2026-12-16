using IWEngine.Formats;

namespace IWEngine;

/// <summary>
/// The sounds of a level: the track that plays all over it, the gusts and far off gunfire heard now and then, and the
/// wires, leaves and fires that sound where they are.
/// </summary>
[Title( "Call of Duty Ambience" ), Category( "Call of Duty" ), Icon( "surround_sound" )]
[Alias( "IW3.Cod4Ambience", "Cod4Ambience" )]
public sealed class IWAmbience : Component
{
	/// <summary>The game it is from, by the ident of its mount.</summary>
	[Property, Hide] public string GameIdent { get; set; } = IWGameMount.FirstIdent;
	IWGameMount ContentMount => IWGameMount.Of( GameIdent );

	/// <summary>The level's zone.</summary>
	[Property] public string Map { get; set; }
	/// <summary>How loud it all is, against the game's own.</summary>
	[Property, Range( 0, 2 )] public float Volume { get; set; } = 1;

	sealed class Emitter
	{
		public Vector3 Position;
		/// <summary>For what sounds all along a line, its two ends: it is heard from wherever on it is nearest.</summary>
		public (Vector3 From, Vector3 To)? Line;
		public SoundAliasData Sound;
		public SoundHandle Handle;
		/// <summary>Started from its beginning, and to be moved to somewhere along it.</summary>
		public bool Unplaced;
	}

	IWGameMount _mount;
	AmbienceData _ambience;
	SoundHandle _track, _event;
	readonly List<Emitter> _emitters = [];
	string _lastEvent;
	TimeUntil _nextEvent, _nextCheck;
	float _volume;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( Map ) || ContentMount is not { } mount ) return;
		_mount = mount;
		_ambience = mount.Ambience( Map );
		foreach ( var place in mount.PlacedEffects( Map ) )
		{
			if ( mount.PickAlias( place.Sound, Map ) is not { } sound ) continue;
			_emitters.Add( new Emitter { Position = new Vector3( place.Origin.X, place.Origin.Y, place.Origin.Z ), Sound = sound } );
		}
		StartTrack();
		WaitForEvent();
	}

	/// <summary>Adds something else that sounds where it is, or all along a line.</summary>
	internal void Add( string alias, Vector3 at, Vector3? to = null )
	{
		if ( Application.IsDedicatedServer || ContentMount?.PickAlias( alias, Map ) is not { } sound || System.IO.Path.GetFileNameWithoutExtension( sound.File ) == "null" ) return;
		_emitters.Add( new Emitter { Position = at, Sound = sound, Line = to is { } end ? (at, end) : null } );
	}

	void StartTrack()
	{
		_volume = Volume;
		// the game fades a level's track in over two seconds
		_track = Everywhere( _mount.PlayAlias( _mount.PickAlias( _ambience.Track, Map ), Volume, 2 ) );
	}

	/// <summary>Makes a sound one that is heard the same wherever the listener is.</summary>
	static SoundHandle Everywhere( SoundHandle handle )
	{
		if ( handle is null ) return null;
		handle.ListenLocal = true;
		return InHead( handle );
	}

	/// <summary>Has a sound that was started for one player heard the same whichever way they face and wherever they go.</summary>
	internal static SoundHandle InHead( SoundHandle handle )
	{
		if ( handle is null ) return null;
		handle.SpacialBlend = 0;
		handle.DistanceAttenuation = false;
		Plain( handle );
		return handle;
	}

	// the game neither muffles a sound behind a wall nor with distance, and nothing coming closer sounds higher in it
	static void Plain( SoundHandle handle )
	{
		handle.DopplerScale = 0;
		handle.OcclusionEnabled = false;
		handle.ReverbEnabled = false;
		handle.AirAbsorption = false;
	}

	void WaitForEvent() => _nextEvent = Game.Random.Float( _ambience.MinDelay, _ambience.MaxDelay );

	protected override void OnUpdate()
	{
		if ( _mount is null ) return;
		if ( _volume != Volume )
		{
			StopAll( 0 );
			StartTrack();
		}

		if ( _ambience.Events.Count > 0 )
		{
			// the wait for the next is counted from the end of the last
			if ( _event is { IsPlaying: true } ) WaitForEvent();
			else if ( _nextEvent )
			{
				_event = Everywhere( _mount.PlayAlias( _mount.PickAlias( PickEvent(), Map ), Volume ) );
				WaitForEvent();
			}
		}

		var listener = Sound.Listener.Position;
		foreach ( var emitter in _emitters )
		{
			if ( emitter.Line is not { } line ) continue;
			var along = line.To - line.From;
			emitter.Position = line.From + along * ((listener - line.From).Dot( along ) / MathF.Max( along.LengthSquared, 1 )).Clamp( 0, 1 );
			if ( emitter.Handle is { IsValid: true } moved ) moved.Position = emitter.Position;
		}
		if ( !_nextCheck ) return;
		_nextCheck = 0.2f;
		foreach ( var emitter in _emitters )
		{
			// only what is near enough to hear is played
			float away = emitter.Position.Distance( listener ), reach = emitter.Sound.MaxDistance;
			bool playing = emitter.Handle is { IsPlaying: true };
			if ( playing && away > reach * 1.1f + 50 )
			{
				emitter.Handle.Stop( 0.1f );
				emitter.Handle = null;
			}
			else if ( !playing && away < reach )
			{
				emitter.Handle = _mount.PlayAlias( emitter.Sound, Volume, 0.2f );
				if ( emitter.Handle is not { } handle ) { emitter.Sound.MaxDistance = 0; continue; }
				Place( handle, emitter.Sound, emitter.Position );
				emitter.Unplaced = emitter.Sound.Loops;
			}

			// two of a kind side by side should not keep time with each other; how long a sound is is known once it has loaded
			if ( emitter.Unplaced && emitter.Handle is { IsValid: true, SoundFile: { IsLoaded: true } file } started )
			{
				emitter.Unplaced = false;
				if ( file.Duration > 0 ) started.Time = Game.Random.Float( 0, file.Duration * 0.95f );
			}
		}
	}

	/// <summary>Puts a sound somewhere in the level, heard as far off as its alias says.</summary>
	internal static SoundHandle Place( SoundHandle handle, SoundAliasData sound, Vector3 position )
	{
		if ( handle is null ) return null;
		handle.Position = position;
		handle.Distance = sound.MaxDistance;
		// the game's fade: full to the near distance, then to nothing at the far one
		float near = sound.MinDistance / MathF.Max( sound.MaxDistance, 1 );
		handle.Falloff = sound.Fade is { Length: >= 4 } fade ? Fade( near, fade ) : Fade( near );
		Plain( handle );
		return handle;
	}

	/// <summary>A fade from the near distance along a curve of the game's, given as how far along and how loud there.</summary>
	static Curve Fade( float near, float[] points )
	{
		near = near.Clamp( 0.001f, 0.99f );
		var at = new List<(float X, float Y)> { (0, points[1]) };
		for ( int i = 0; i + 1 < points.Length; i += 2 ) at.Add( (near + points[i] * (1 - near), points[i + 1]) );
		float Slope( int i ) => i < 0 || i + 1 >= at.Count ? 0 : (at[i + 1].Y - at[i].Y) / MathF.Max( at[i + 1].X - at[i].X, 0.0001f );
		return new Curve( at.Select( ( p, i ) => new Curve.Frame( p.X, p.Y, -Slope( i - 1 ), Slope( i ) ) { Mode = Curve.HandleMode.Linear } ).ToArray() );
	}

	static Curve Fade( float near )
	{
		near = near.Clamp( 0.001f, 0.99f );
		float slope = 1 / (1 - near);
		return new Curve( new Curve.Frame( 0, 1, 0, 0 ) { Mode = Curve.HandleMode.Linear }, new Curve.Frame( near, 1, 0, -slope ) { Mode = Curve.HandleMode.Linear }, new Curve.Frame( 1, 0, slope, 0 ) { Mode = Curve.HandleMode.Linear } );
	}

	/// <summary>The next of the sounds heard now and then, by how likely each is, and not the last one again.</summary>
	string PickEvent()
	{
		var choices = _ambience.Events.Where( e => e.Alias != _lastEvent ).ToList();
		if ( choices.Count == 0 ) choices = _ambience.Events;
		float at = Game.Random.Float( 0, choices.Sum( e => e.Weight ) );
		foreach ( var (alias, weight) in choices )
		{
			_lastEvent = alias;
			if ( (at -= weight) <= 0 ) break;
		}
		return _lastEvent;
	}

	void StopAll( float fade )
	{
		_track?.Stop( fade );
		_event?.Stop( fade );
		foreach ( var emitter in _emitters )
		{
			emitter.Handle?.Stop( fade );
			emitter.Handle = null;
		}
		_track = _event = null;
	}

	protected override void OnDisabled() => StopAll( 0.2f );

	protected override void OnEnabled()
	{
		if ( _mount is not null ) StartTrack();
	}
}
