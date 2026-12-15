namespace IW3;

/// <summary>
/// Plays the effects a level places with its createfx script once the level runs. Its rain and light snow are left to
/// <see cref="Cod4Rain"/>, which falls wherever the player goes.
/// </summary>
[Hide]
public sealed class Cod4LevelEffects : Component
{
	/// <summary>The level's zone.</summary>
	[Property] public string Map { get; set; }

	readonly List<Cod4Fx.Instance> _playing = new();

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Cod4Weapon.ContentMount is not { } mount || string.IsNullOrEmpty( Map ) ) return;
		foreach ( var fx in mount.PlacedEffects( Map ) )
		{
			if ( fx.Effect is null ) continue;
			if ( fx.Effect.StartsWith( "weather/rain", StringComparison.OrdinalIgnoreCase ) || fx.Effect.StartsWith( "weather/snow_light", StringComparison.OrdinalIgnoreCase ) ) continue;
			var frame = new Transform( new Vector3( fx.Origin.X, fx.Origin.Y, fx.Origin.Z ), Rotation.From( fx.Angles.X, fx.Angles.Y, fx.Angles.Z ) );
			// a one-shot effect's delay below zero starts it that long ago, so what loops in it is already running;
			// a looping effect plays again after each delay
			var playing = fx.Loop
				? Cod4Fx.Play( Scene, fx.Effect, frame, repeat: MathF.Max( fx.Delay, 0.05f ) )
				: Cod4Fx.Play( Scene, fx.Effect, frame, delay: MathF.Min( fx.Delay, 0 ) );
			if ( playing is not null ) _playing.Add( playing );
		}
	}

	protected override void OnDestroy()
	{
		// the level is going: what its effects spawned goes with it, and so do the effects they started
		foreach ( var fx in _playing ) fx.End();
		_playing.Clear();
	}
}
