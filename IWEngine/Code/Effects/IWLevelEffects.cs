namespace IWEngine;

/// <summary>
/// Plays the effects a level places with its createfx script once the level runs. Its rain and light snow are left to
/// <see cref="IWRain"/>, which falls wherever the player goes.
/// </summary>
[Hide]
[Alias( "IW3.Cod4LevelEffects", "Cod4LevelEffects" )]
public sealed class IWLevelEffects : Component
{
	/// <summary>The game it is from, by the ident of its mount.</summary>
	[Property, Hide] public string GameIdent { get; set; } = IWGameMount.FirstIdent;
	IWGameMount ContentMount => IWGameMount.Of( GameIdent );

	/// <summary>The level's zone.</summary>
	[Property] public string Map { get; set; }

	readonly List<IWFx.Instance> _playing = new();

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || ContentMount is not { } mount || string.IsNullOrEmpty( Map ) ) return;
		foreach ( var fx in mount.PlacedEffects( Map ) )
		{
			if ( fx.Effect is null ) continue;
			if ( fx.Effect.StartsWith( "weather/rain", StringComparison.OrdinalIgnoreCase ) || fx.Effect.StartsWith( "weather/snow_light", StringComparison.OrdinalIgnoreCase ) ) continue;
			var frame = new Transform( new Vector3( fx.Origin.X, fx.Origin.Y, fx.Origin.Z ), Rotation.From( fx.Angles.X, fx.Angles.Y, fx.Angles.Z ) );
			// a one-shot effect's delay below zero starts it that long ago, so what loops in it is already running;
			// a looping effect plays again after each delay
			var playing = fx.Loop
				? IWFx.Play( Scene, mount, fx.Effect, frame, repeat: MathF.Max( fx.Delay, 0.05f ) )
				: IWFx.Play( Scene, mount, fx.Effect, frame, delay: MathF.Min( fx.Delay, 0 ) );
			if ( playing is not null ) _playing.Add( playing );
		}
	}

	/// <summary>Sets off what a level's scripts call by a number (exploder). Whoever asks for it ends it.</summary>
	internal static List<IWFx.Instance> Explode( Scene scene, IWGameMount mount, string map, int number )
	{
		var playing = new List<IWFx.Instance>();
		if ( Application.IsDedicatedServer || mount is null || string.IsNullOrEmpty( map ) || mount.GetZone( map ) is not { } loaded ) return playing;
		foreach ( var fx in loaded.Zone.ReadPlacedEffects( true ).Where( p => p.Exploder == number && p.Effect is not null ) )
		{
			var frame = new Transform( new Vector3( fx.Origin.X, fx.Origin.Y, fx.Origin.Z ), Rotation.From( fx.Angles.X, fx.Angles.Y, fx.Angles.Z ) );
			if ( IWFx.Play( scene, mount, fx.Effect, frame, delay: MathF.Max( fx.Delay, 0 ) ) is { } one ) playing.Add( one );
		}
		return playing;
	}

	protected override void OnDestroy()
	{
		// the level is going: what its effects spawned goes with it, and so do the effects they started
		foreach ( var fx in _playing ) fx.End();
		_playing.Clear();
	}
}
