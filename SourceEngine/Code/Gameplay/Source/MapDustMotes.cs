using System;

namespace Source1;

public sealed class MapDustMotes : ParticleEmitter, IMapInput
{
	[Property] public string Mount { get; set; }
	[Property] public Vector3 Size { get; set; }
	[Property] public List<Vector4[]> Brushes { get; set; } = [];
	[Property] public Color Tint { get; set; }
	[Property] public Vector2 SizeRange { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float FallSpeed { get; set; }
	[Property] public float Distance { get; set; }

	ParticleEffect effect;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || MountedEffects.SpriteTexture( "particle/sparkles", Mount ) is not { } texture )
		{
			Enabled = false;
			return;
		}

		effect = GetComponent<ParticleEffect>();
		effect.OnPostStep += UpdateMotes;
		var renderer = GameObject.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = Sprite.FromTexture( texture );
		renderer.Lighting = false;
		renderer.Additive = false;
		renderer.SortMode = ParticleSpriteRenderer.ParticleSortMode.ByDistance;
	}

	public override bool Emit( ParticleEffect target )
	{
		for ( int i = 0; i < 10; i++ )
		{
			var offset = Particles.InCube( 0.5f ) * Size;
			if ( !Contains( offset ) ) continue;
			if ( target.Emit( WorldPosition + offset, Delta ) is not { } p ) return false;
			p.Velocity = Particles.InCube( Speed ) - Vector3.Up * FallSpeed;
			p.Color = Tint;
			p.StartScale = Game.Random.Float( SizeRange.x, SizeRange.y ) * (2f / 10000);
			return true;
		}
		return false;
	}

	bool Contains( Vector3 offset )
	{
		foreach ( var brush in Brushes )
		{
			bool inside = true;
			foreach ( var plane in brush )
			{
				if ( Vector3.Dot( new Vector3( plane.x, plane.y, plane.z ), offset ) <= plane.w ) continue;
				inside = false;
				break;
			}
			if ( inside ) return true;
		}
		return Brushes.Count == 0;
	}

	void UpdateMotes( float dt )
	{
		if ( Scene.Camera is not { } camera ) return;
		var origin = camera.WorldPosition;
		var forward = camera.WorldRotation.Forward;
		foreach ( var p in effect.Particles )
		{
			var v = p.Velocity;
			p.Velocity = new Vector3( v.x.Approach( 0, 50 * dt ), v.y.Approach( 0, 50 * dt ), v.z );
			var depth = Vector3.Dot( p.Position - origin, forward );
			if ( depth <= 0 || depth >= Distance )
			{
				p.Alpha = 0;
				continue;
			}

			// Motes keep a constant apparent size as the camera moves.
			p.Size = p.StartScale * depth;
			var fade = Loop ? 0.5f - 0.5f * MathF.Cos( MathF.Tau * p.LifeDelta ) : 1;
			p.Alpha = fade * (1 - depth / Distance);
		}
	}

	public void TurnOn() => Enabled = true;
	public void TurnOff() => Enabled = false;

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"turnon" => this.Call( nameof( TurnOn ) ),
		"turnoff" => this.Call( nameof( TurnOff ) ),
		_ => null
	};
}
