namespace IWEngine;

/// <summary>The game's earthquakes, which shake the view of whoever is near: CG_ShakeCamera.</summary>
[Alias( "IW3.Cod4Shake", "Cod4Shake" )]
public sealed class IWShake : Component, ICameraModifier
{
	sealed record Quake( Vector3 Position, float Scale, float Duration, float Radius, float Start );

	readonly List<Quake> _quakes = [];
	float _phase;

	/// <summary>Shakes the view, by the game's scale, less the further from its middle and as it runs out.</summary>
	internal static void Add( Scene scene, Vector3 position, float scale, float duration, float radius )
	{
		if ( Application.IsDedicatedServer || scene is null ) return;
		var shake = scene.GetAllComponents<IWShake>().FirstOrDefault();
		if ( !shake.IsValid() )
		{
			var go = scene.CreateObject( true );
			go.Name = "Call of Duty earthquakes";
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			shake = go.AddComponent<IWShake>();
		}
		if ( shake._quakes.Count == 0 ) shake._phase = Game.Random.Float( -MathF.PI, MathF.PI );
		shake._quakes.Add( new Quake( position, scale, duration, radius, Time.Now ) );
	}

	int ICameraModifier.CameraOrder => 300;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		_quakes.RemoveAll( q => Time.Now - q.Start >= q.Duration );
		// only the strongest of them is felt
		float strongest = 0, scale = 0;
		foreach ( var quake in _quakes )
		{
			float now = (1 - (Time.Now - quake.Start) / quake.Duration) * quake.Scale;
			float here = now * (1 - view.Position.Distance( quake.Position ) / quake.Radius);
			if ( here > strongest ) (strongest, scale) = (here, now);
		}
		if ( strongest <= 0 ) return;

		float share = MathF.Min( strongest, 1 ) * scale, beat = Time.Now / 0.6f * MathF.PI;
		view.Rotation *= new Angles( MathF.Sin( beat * 8 + _phase ) * 18 * share, MathF.Sin( beat * 15 + _phase ) * 16 * share, MathF.Sin( beat * 12 + _phase ) * 10 * share ).ToRotation();
	}
}
