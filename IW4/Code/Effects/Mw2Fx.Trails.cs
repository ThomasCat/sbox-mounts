using IW4.Formats;

namespace IW4;

/// <summary>
/// The smoke a rocket leaves behind it. An effect that has a trail drops a point every so far along its way, each of which
/// drifts, grows and fades by itself, and the trail's section is drawn from each point to the next.
/// </summary>
public sealed partial class Mw2Fx
{
	internal sealed class Trail
	{
		public FxElemData Elem;
		/// <summary>The points it has left that still show, the oldest first, each with how far along it is.</summary>
		public readonly List<(Particle Point, float Distance)> Points = [];
	}

	/// <summary>Drops the points an effect has come to since it was last looked at (FX_UpdateEffectPartial).</summary>
	void LeaveTrails( Instance instance, float now, Vector3 camera )
	{
		var def = instance.Def;
		if ( instance.Trails is null )
		{
			instance.Trails = [];
			for ( int e = 0; e < Math.Min( def.LoopingCount + def.OneShotCount, def.Elems.Length ); e++ )
				if ( def.Elems[e] is { Type: FxElemType.Trail, Trail: not null, Visuals.Length: > 0 } elem ) instance.Trails.Add( new Trail { Elem = elem } );
		}
		if ( instance.Trails.Count == 0 ) return;

		var to = instance.CurrentFrame;
		if ( instance.Last is not { } from ) { instance.Last = to; return; }
		float step = from.Position.Distance( to.Position );
		if ( step < 0.01f ) return;

		float begun = instance.Distance;
		instance.Last = to;
		instance.Distance = begun + step;
		foreach ( var trail in instance.Trails )
		{
			float split = trail.Elem.Trail.SplitDistance;
			// the first is where the effect began
			int next = begun == 0 ? 0 : (int)MathF.Floor( begun / split ) + 1;
			for ( ; next * split <= instance.Distance; next++ )
			{
				float share = (next * split - begun) / step;
				var at = new Transform( Vector3.Lerp( from.Position, to.Position, share ), Rotation.Slerp( from.Rotation, to.Rotation, share ) );
				if ( SpawnAt( instance, trail.Elem, now - Time.Delta * (1 - share), now, camera, at ) is { } point ) trail.Points.Add( (point, next * split) );
			}
		}
	}

	readonly record struct Section( Vector3 Position, Vector3 Across, Vector3 Up, Color Color, float U );

	void DrawTrails( float now, Vector3 camera, Rotation view )
	{
		foreach ( var instance in _instances )
		{
			if ( instance.Trails is null || instance.Ended ) continue;
			foreach ( var trail in instance.Trails ) DrawTrail( instance, trail, now, camera, view );
		}
	}

	void DrawTrail( Instance instance, Trail trail, float now, Vector3 camera, Rotation view )
	{
		var (elem, shape) = (trail.Elem, trail.Elem.Trail);
		if ( trail.Points.Count == 0 || Mw2Weapon.ContentMount is not { } mount ) return;
		var material = mount.EffectMaterial( elem.Visuals[0] );
		if ( material.Texture is null || material.Blend == 4 ) return;
		float feather = material.Blend == 3 ? 0 : material.Feather;
		float scroll = shape.ScrollTime == 0 ? 0 : -(now * 1000 / shape.ScrollTime % 1);

		Section Of( Particle point, float distance, Vector3 position, float at )
		{
			var look = Look( point, at );
			var axes = point.SpawnFrame?.Rotation ?? Rotation.Identity;
			var (left, up) = (axes.Left, axes.Up);
			float s = MathF.Sin( look.Rotation ), c = MathF.Cos( look.Rotation );
			return new Section( position, (left * c + up * s) * look.Size.x, (up * c - left * s) * look.Size.y, look.Color, distance / shape.RepeatDistance + scroll );
		}

		Section? last = null;
		float lastAge = 0;
		foreach ( var (point, distance) in trail.Points )
		{
			float age = (now - point.Born) / point.Life;
			var section = Of( point, distance, point.Position, now );
			// the first there ever was has nothing behind it to blend into
			if ( distance == 0 ) section = section with { Color = section.Color.WithAlpha( 0 ) };
			if ( last is { } before && age < 1 )
			{
				// where the one behind has run out, the trail ends part of the way to it
				if ( lastAge >= 1 )
				{
					float share = (1 - lastAge) / (age - lastAge);
					before = before with { Position = Vector3.Lerp( before.Position, section.Position, share ), U = MathX.Lerp( before.U, section.U, share ) };
				}
				Stretch( before, section );
			}
			(last, lastAge) = (section, age);
		}

		// and on to where what leaves it is now
		if ( last is { } end && lastAge < 1 && !instance.Stopped && instance.Last is { } head && instance.Distance > trail.Points[^1].Distance + 0.1f )
		{
			var newest = trail.Points[^1].Point;
			Stretch( end, Of( newest, instance.Distance, head.Position, newest.Born ) );
		}

		void Stretch( in Section a, in Section b )
		{
			if ( a.Color.a <= 0.002f && b.Color.a <= 0.002f ) return;
			// the image is cut where it starts again, as it is drawn without going round
			float length = b.U - a.U;
			for ( float u = a.U; u < b.U - 0.0001f; )
			{
				float whole = MathF.Floor( u + 0.0001f ), until = MathF.Min( whole + 1, b.U );
				var from = Between( a, b, (u - a.U) / length );
				var to = Between( a, b, (until - a.U) / length );
				foreach ( var edge in shape.Edges ) Flat( edge, from, to, MathF.Max( u - whole, 0 ), until - whole );
				u = until;
			}
		}

		static Section Between( in Section a, in Section b, float share ) => share <= 0 ? a : share >= 1 ? b
			: new( Vector3.Lerp( a.Position, b.Position, share ), Vector3.Lerp( a.Across, b.Across, share ), Vector3.Lerp( a.Up, b.Up, share ), Color.Lerp( a.Color, b.Color, share ), MathX.Lerp( a.U, b.U, share ) );

		void Flat( in (System.Numerics.Vector2 A, System.Numerics.Vector2 B, float VA, float VB) edge, in Section from, in Section to, float u0, float u1 )
		{
			static Vector3 Place( in Section s, System.Numerics.Vector2 at ) => s.Position + s.Across * at.X + s.Up * at.Y;
			Vector3 a = Place( from, edge.A ), b = Place( from, edge.B ), c = Place( to, edge.B ), d = Place( to, edge.A );
			var normal = material.Falloff ? Vector3.Cross( b - a, d - a ).Normal : default;
			var middle = (a + c) / 2;
			_quads.Add( new Quad
			{
				Distance = camera.DistanceSquared( middle ),
				Sort = elem.SortOrder,
				Texture = material.Texture,
				Blend = material.Blend,
				Cloud = material.Blend == 0 && from.Across.Length > camera.Distance( middle ) * CloudSize,
				A = Shade( material, from.Color, a, u0, edge.VA, normal, feather, camera, view.Forward ),
				B = Shade( material, from.Color, b, u0, edge.VB, normal, feather, camera, view.Forward ),
				C = Shade( material, to.Color, c, u1, edge.VB, normal, feather, camera, view.Forward ),
				D = Shade( material, to.Color, d, u1, edge.VA, normal, feather, camera, view.Forward ),
			} );
		}
	}

	/// <summary>Forgets the points that have run out, but for the last of them, which the trail is still ending at.</summary>
	static void TrimTrails( Instance instance )
	{
		if ( instance.Trails is null ) return;
		foreach ( var trail in instance.Trails )
		{
			int gone = 0;
			while ( gone < trail.Points.Count && trail.Points[gone].Point.Dead ) gone++;
			if ( gone > 1 ) trail.Points.RemoveRange( 0, gone - 1 );
		}
	}
}
